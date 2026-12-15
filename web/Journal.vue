<script setup lang="ts">
import { ref, computed } from "vue";
const props = defineProps<{ logs: any[]; port: number }>();
const emit = defineEmits(["refresh"]);
const current = ref<any>(),
  other = ref<any>(),
  original = ref(false),
  error = ref(""),
  filter = ref(""),
  pretty = ref(true);
const selected = computed(() =>
  props.logs.filter((e) =>
    (
      e.command +
      " " +
      e.client +
      " " +
      e.status +
      " " +
      e.reason +
      " " +
      e.outcome
    )
      .toLowerCase()
      .includes(filter.value.toLowerCase()),
  ),
);
let version = 0;
async function api(path: string, post = false) {
  const r = await fetch("/api/log/" + path, {
    method: post ? "POST" : "GET",
    headers: { "X-MockLab": "1" },
  });
  if (!r.ok) throw Error("Запись недоступна. Возможно, журнал уже обновился.");
  if (path !== "clear") return r.json();
}
async function open(id: number, raw = false, compare = 0) {
  const ticket = ++version;
  error.value = "";
  const load = (key: number) => api(key + (raw ? "/raw" : ""), raw);
  try {
    const pair = await Promise.all([load(id), compare ? load(compare) : null]);
    if (ticket !== version) return;
    if (original.value !== raw) pretty.value = !raw;
    current.value = pair[0];
    other.value = pair[1];
    original.value = raw;
  } catch (e) {
    error.value = String(e);
  }
}
function close() {
  version++;
  current.value = other.value = null;
  original.value = false;
}
async function repeat() {
  if (
    !confirm(
      "Повтор выполнится локально по текущим правилам и может изменить данные или погасить сессию. Продолжить?",
    )
  )
    return;
  const prev = current.value.entry.id;
  try {
    const next = await api(prev + "/repeat", true);
    emit("refresh");
    await open(next.id, false, prev);
  } catch (e) {
    error.value = String(e);
  }
}
async function clear() {
  if (!confirm("Удалить историю всех сервисов?")) return;
  await api("clear", true);
  close();
  emit("refresh");
}
function body(s: string) {
  if (pretty.value)
    try {
      return JSON.stringify(JSON.parse(s), null, 2);
    } catch {}
  return s || "∅";
}
function save() {
  const url = URL.createObjectURL(
    new Blob([JSON.stringify(current.value, null, 2)], {
      type: "application/json",
    }),
  );
  const a = document.createElement("a");
  a.href = url;
  a.download =
    "MockLab-" +
    current.value.entry.id +
    (original.value ? "-RAW" : "") +
    ".json";
  a.click();
  URL.revokeObjectURL(url);
}
function headers(h: any) {
  return (
    Object.entries(h)
      .flatMap(([k, vs]) => (vs as string[]).map((v) => k + ": " + v))
      .join("\n") || "∅"
  );
}
</script>
<template>
  <section>
    <input
      v-model="filter"
      placeholder="Команда, IP, статус, правило"
      style="flex: 1"
    />
    <span>{{ selected.length }} записей · :{{ port }}</span
    ><button @click="clear">Очистить всё</button>
  </section>
  <p v-if="error" class="bad">{{ error }}</p>
  <p v-if="!selected.length">
    Нет подходящих запросов. История появится после завершения вызова.
  </p>
  <article class="row" v-for="e in selected" :key="e.id" @click="open(e.id)">
    <small
      >#{{ e.id }} · {{ new Date(e.time).toLocaleTimeString() }} ·
      {{ e.client }}</small
    >
    <b>{{ e.command }}</b
    ><span>{{ e.reason }}</span
    ><code
      :class="{ bad: e.status >= 400 || !e.status || e.outcome.includes('_') }"
      >{{ e.status === "" ? "Пустой код" : e.status || "—" }} · {{ e.outcome }}</code
    >{{ e.ms }} мс
  </article>
  <div class="shade" v-if="current" @click.self="close">
    <aside class="inspect">
      <section>
        <h2>Вызов #{{ current.entry.id }}</h2>
        <button @click="open(current.entry.id, !original, other?.entry.id)">
          {{ original ? "Скрыть секреты" : "Показать оригинал" }}
        </button>
        <button v-if="original" @click="pretty = !pretty">
          {{ pretty ? "Как передано" : "Форматировать" }}
        </button>
        <button @click="save">Экспорт JSON</button
        ><button @click="repeat">Повторить</button>
        <button @click="close">✕</button>
      </section>
      <p :class="{ bad: original }">
        {{
          original
            ? "Оригинал и экспорт содержат секреты."
            : "Маскирование известных секретов включено. Проверьте персональные данные перед передачей файла."
        }}
      </p>
      <select
        :value="other?.entry.id || 0"
        @change="open(current.entry.id, original, Number($event.target.value))"
      >
        <option :value="0">Сравнить с другим вызовом…</option>
        <option
          v-for="e in logs.filter((e) => e.id !== current.entry.id)"
          :value="e.id"
        >
          #{{ e.id }} · {{ e.command }} · {{ e.outcome }}
        </option>
      </select>
      <p class="bad">{{ error }}</p>
      <div class="pair">
        <div v-for="x in [current, other].filter(Boolean)" :key="x.entry.id">
          <h3>
            #{{ x.entry.id }} · {{ x.entry.command }} · {{ x.entry.ms }} мс
          </h3>
          <small
            >{{ new Date(x.entry.time).toLocaleString() }} ·
            {{ x.entry.client }}</small
          >
          <ol>
            <li v-for="line in x.trace">{{ line }}</li>
          </ol>
          <h3>Запрос</h3>
          <pre>{{ x.entry.scheme }} · {{ x.verb }} {{ x.target }} {{ x.entry.protocol }}</pre>
          <template v-for="side in ['request', 'response']">
            <h3 v-if="side === 'response'">
              Ответ · {{ x.entry.status === "" ? "пустой код" : x.entry.status || "соединение прервано" }}
            </h3>
            <small>Заголовки</small>
            <pre
              :class="{
                diff:
                  other &&
                  headers(other[side + 'Headers']) !==
                    headers(current[side + 'Headers']),
              }"
              >{{ headers(x[side + "Headers"]) }}</pre
            >
            <small
              >Тело
              {{ side === "request" && x.base64 ? " · Base64" : "" }}</small
            >
            <pre
              :class="{
                diff: other && other[side + 'Body'] !== current[side + 'Body'],
              }"
              >{{ body(x[side + "Body"]) }}</pre
            >
          </template>
        </div>
      </div>
    </aside>
  </div>
</template>
<style scoped>
.row {
  cursor: pointer;
  margin-top: 8px;
}
.row:hover {
  background: #e5f4f4;
}
.inspect {
  width: min(1280px, 98%);
}
.pair {
  display: flex;
  gap: 22px;
}
.pair > div {
  flex: 1;
  min-width: 0;
}
pre {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  padding: 14px;
  background: #13243a;
  color: #d4ede8;
  border-radius: 8px;
  font-size: 14px;
}
.diff {
  border-left: 5px solid #efae42;
}
ol {
  line-height: 1.75;
  color: #116154;
  background: #ebf9f4;
  padding: 14px 14px 14px 38px;
}
h2 {
  margin-right: auto;
}
@media (max-width: 720px) {
  .pair {
    display: block;
  }
}
</style>
