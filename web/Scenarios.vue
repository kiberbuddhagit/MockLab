<script setup lang="ts">
import ResponseOptions from "./ResponseOptions.vue";
import { computed, ref } from "vue";
const props = defineProps<{
  port: number;
  state: any;
  modes: Function;
  labels: any;
}>();
const emit = defineEmits(["refresh"]);
const draft = ref<any>(),
  note = ref(""),
  snap = ref("");
const here = (item: any) => item.port === props.port;
const commands = computed(() => props.state.commands.filter(here));
const plans = computed(() => (props.state.plans || []).filter(here));
const snapshots = computed(() => (props.state.snapshots || []).filter(here));
const run = (p: any) =>
  props.state.runs.find((r) => here(r.plan) && r.plan.name === p.name);
function step(c = commands.value[0]) {
  return {
    key: c.key,
    response: JSON.parse(JSON.stringify(c.default)),
    count: 1,
    chance: 100,
    jitter: 0,
    disconnect: false,
  };
}
function edit(p?: any) {
  draft.value = p
    ? JSON.parse(JSON.stringify(p))
    : { port: props.port, name: "", tester: "", loop: false, steps: [step()] };
}
function example() {
  edit();
  const find = (m: string) => commands.value.find((c) => c.method === m);
  const fail = step(find("getCountryList"));
  fail.response.mode = "invalid";
  const login = step(find("getSession"));
  login.response.mode = "normal";
  draft.value.name = "Переавторизация RX";
  const ok = step(find("getCountryList"));
  ok.response.mode = "normal";
  draft.value.steps = [
    login,
    ok,
    fail,
    JSON.parse(JSON.stringify(login)),
    JSON.parse(JSON.stringify(ok)),
  ];
}
async function control(action: string, name = "", body?: any) {
  note.value = "";
  if (
    ["delete", "restore", "forget"].includes(action) &&
    !confirm("Применить действие к «" + name + "»?")
  )
    return;
  const path = action
    ? "/" + props.port + "/" + action + "?name=" + encodeURIComponent(name)
    : "";
  try {
    const result = await fetch("/api/scenarios" + path, {
      method: "POST",
      headers: { "X-MockLab": "1", "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    if (!result.ok) throw Error();
    if (!action) draft.value = null;
    if (action === "capture") snap.value = "";
    emit("refresh");
  } catch {
    note.value = "Операция не выполнена. Проверьте команды, диапазоны и JSON.";
  }
}
const status = {
  running: "Выполняется",
  paused: "Пауза",
  finished: "Завершён",
};
</script>
<template>
  <section>
    <button class="primary" :disabled="!commands.length" @click="edit()">
      ＋ Сценарий
    </button>
    <button
      v-if="
        commands.some((c) => c.method === 'getSession') &&
        commands.some((c) => c.method === 'getCountryList')
      "
      @click="example"
    >
      Пример переавторизации
    </button>
  </section>
  <p>
    Разовый ответ имеет приоритет. Посторонние команды не сдвигают шаг. Сценарии
    запускаются вручную.
  </p>
  <article v-for="p in plans" :key="p.name">
    <b
      >{{ p.name
      }}<small
        >{{ p.tester || "Весь порт" }} · {{ p.steps.length }} шагов</small
      ></b
    >
    <span v-if="run(p)"
      >{{ status[run(p).status] }} · шаг {{ run(p).index + 1 }} ·
      {{ run(p).used }} / {{ p.steps[run(p).index].count }}</span
    >
    <button @click="control('start', p.name)">
      {{ run(p) ? "Сначала" : "Запустить" }}
    </button>
    <button
      v-if="run(p)?.status === 'running'"
      @click="control('pause', p.name)"
    >
      Пауза
    </button>
    <button
      v-if="run(p)?.status === 'paused'"
      @click="control('resume', p.name)"
    >
      Продолжить
    </button>
    <button v-if="run(p)" @click="control('stop', p.name)">Сбросить</button>
    <button @click="edit(p)">Изменить</button
    ><button @click="control('delete', p.name)">Удалить</button>
  </article>
  <h2>Снимки стенда</h2>
  <p>
    До перезапуска. Восстановление заменит команды, данные, сессии и прогресс
    сценариев этого порта.
  </p>
  <section>
    <input v-model.trim="snap" placeholder="Название снимка" /><button
      :disabled="!snap || snapshots.some((s) => s.name === snap)"
      @click="control('capture', snap)"
    >
      Сохранить снимок
    </button>
  </section>
  <article v-for="s in snapshots">
    <b>{{ s.name }}</b
    ><button @click="control('restore', s.name)">Восстановить</button
    ><button @click="control('forget', s.name)">Удалить</button>
  </article>
  <p class="bad">{{ note }}</p>
  <div v-if="draft" class="shade">
    <aside>
      <button style="float: right" @click="draft = null">✕</button>
      <h2>Последовательность</h2>
      <label>Название<input v-model.trim="draft.name" /></label>
      <label
        >X-MockLab-Tester · пусто для всего порта<input
          v-model.trim="draft.tester"
      /></label>
      <label
        ><input type="checkbox" v-model="draft.loop" /> Повторять по
        кругу</label
      >
      <fieldset v-for="(s, i) in draft.steps" :key="i">
        <legend>Шаг {{ i + 1 }}</legend>
        <select
          v-model="s.key"
          @change="draft.steps[i] = step(commands.find((c) => c.key === s.key))"
        >
          <option v-for="c in commands" :value="c.key">
            {{ c.method || c.verb + " " + c.path }}
          </option>
        </select>
        <select v-model="s.response.mode" @change="s.disconnect = false">
          <option
            v-for="m in modes(commands.find((c) => c.key === s.key))"
            :value="m"
          >
            {{ labels[m] }}
          </option>
        </select>
        <ResponseOptions
          @change-mode="s.disconnect = false"
          :reply="s.response"
          :method="
            modes(commands.find((c) => c.key === s.key)).includes('happy')
              ? commands.find((c) => c.key === s.key).method
              : undefined
          "
        />
        <div class="grid">
          <label
            >Вызовов<input type="number" min="1" v-model="s.count"
          /></label>
          <label
            >Вероятность, %<input
              type="number"
              min="0"
              max="100"
              v-model="s.chance"
          /></label>
          <label
            >Задержка, мс<input
              type="number"
              min="0"
              v-model="s.response.delay"
          /></label>
          <label
            >Разброс +0…мс<input type="number" min="0" v-model="s.jitter"
          /></label>
        </div>
        <template v-if="['template', 'static'].includes(s.response.mode)">
          <label>Content-Type<input v-model="s.response.type" /></label>
          <label>HTTP<input type="number" v-model="s.response.status" /></label
          ><textarea rows="4" v-model="s.response.body" />
        </template>
        <label v-if="s.response.mode === 'normal'"
          ><input type="checkbox" v-model="s.disconnect" /> Оборвать связь после
          успешного выполнения</label
        >
        <button
          :disabled="!i"
          @click="draft.steps.splice(i - 1, 0, ...draft.steps.splice(i, 1))"
        >
          ↑ Выше
        </button>
        <button
          :disabled="draft.steps.length === 1"
          @click="draft.steps.splice(i, 1)"
        >
          Убрать
        </button>
      </fieldset>
      <p>Сохранение заменяет сценарий с тем же именем и останавливает его.</p>
      <button @click="draft.steps.push(step())">＋ Шаг</button>
      <button
        class="primary"
        :disabled="!draft.name"
        @click="control('', '', draft)"
      >
        Сохранить сценарий
      </button>
      <p class="bad">{{ note }}</p>
    </aside>
  </div>
</template>
<style scoped>
.grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}
.grid label {
  margin: 8px 0;
}
fieldset {
  border: 1px solid #cdd9e4;
  border-radius: 10px;
  margin: 12px 0;
  padding: 14px;
  min-width: 0;
}
fieldset select,
textarea {
  width: 100%;
  margin-bottom: 8px;
}
article {
  margin-top: 10px;
}
</style>
