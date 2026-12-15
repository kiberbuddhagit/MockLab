<script setup>
import { ref } from "vue";
import {
  ChevronRight,
  Pencil,
  Copy,
  Clock3,
  ArrowDownLeft,
  ArrowUpRight,
  Search,
} from "lucide-vue-next";
import { mask, pretty } from "./openapi.mjs";
import requests from "./requests.json";
import { providerExample } from "./response.mjs";
const props = defineProps([
  "items",
  "labels",
  "builtin",
  "happy",
  "base",
  "logs",
]);
defineEmits(["edit", "copy"]);
const open = ref(null),
  example = ref("");
const mode = (c) =>
  props.happy && props.builtin(c) && c.default.mode === "normal"
    ? "happy"
    : c.default.mode;
const status = (r) =>
  ["abort", "timeout"].includes(r.mode)
    ? "—"
    : r.status === ""
      ? "Пусто"
      : r.status;
const last = (c) => props.logs.find((e) => e.command === (c.method || c.key));
async function toggle(c) {
  if (open.value === c.key) {
    open.value = null;
    return;
  }
  open.value = c.key;
  example.value = "";
  if (props.builtin(c)) {
    const result = await fetch("/api/trivio/examples/" + c.method);
    if (!result.ok) return;
    const body = await result.json();
    if (open.value === c.key) example.value = pretty(body);
  }
}
function incoming(c) {
  return (
    c.requestExample ||
    (props.builtin(c) ? pretty(requests[c.method]) : "Без примера тела")
  );
}
function outgoing(c) {
  const r = c.default;
  if (["abort", "timeout"].includes(r.mode)) return "Соединение будет прервано";
  if (["static", "template"].includes(r.mode)) return r.body || "Пустое тело";
  if (r.overrideBody != null) return r.overrideBody || "Пустое тело";
  if (mode(c) === "happy") return r.happyBody ?? example.value;
  if (mode(c) === "normal") return example.value;
  return providerExample(r.mode, c.method, example.value);
}
</script>
<template>
  <div class="methods">
    <div class="colnames">
      <span>Метод и маршрут</span><span>Поведение</span><span>Задержка</span
      ><span>HTTP</span>
    </div>
    <div
      class="record"
      :class="{ expanded: open === c.key }"
      v-for="c in items"
      :key="c.key"
    >
      <div class="methodRow">
        <button
          class="summary"
          :aria-expanded="open === c.key"
          @click="toggle(c)"
        >
          <div class="identity">
            <ChevronRight /><span :class="['verb', c.verb]">{{ c.verb }}</span>
            <div class="name">
              <b>{{ c.title || c.method || c.path }}</b
              ><small v-if="c.title || c.method">{{ c.path }}</small>
            </div>
          </div>
          <div class="behavior">
            <span>{{ labels[mode(c)] }}</span
            ><small v-if="c.next"
              >Следующий · {{ labels[c.next.mode] }} {{ status(c.next) }}</small
            ><small v-else-if="c.rules?.length"
              >Правил · {{ c.rules.length }}</small
            >
          </div>
          <span class="time"
            ><Clock3 />
            {{ c.default.delay || (c.default.mode === "timeout" ? 60000 : 0) }}
            мс</span
          >
          <span class="status" :class="{ fail: status(c.default) >= 400 }">{{
            status(c.default)
          }}</span>
        </button>
        <button
          class="icon pen"
          :aria-label="'Изменить ' + (c.method || c.path)"
          title="Изменить"
          @click="$emit('edit', c)"
        >
          <Pencil />
        </button>
      </div>
      <div v-if="open === c.key" class="details">
        <section v-if="base">
          <code>{{ base }}{{ c.path }}</code
          ><button
            class="icon"
            title="Копировать адрес"
            @click="$emit('copy', c)"
          >
            <Copy />
          </button>
          <small v-if="last(c)"
            >Последний вызов ·
            {{ new Date(last(c).time).toLocaleTimeString() }} ·
            {{ last(c).client }} · {{ last(c).outcome }}</small
          >
        </section>
        <div class="previews">
          <div>
            <h4>
              <ArrowDownLeft /> Запрос
              <small v-if="c.method">method = {{ c.method }}</small>
            </h4>
            <pre>{{ mask(incoming(c)) }}</pre>
          </div>
          <div>
            <h4>
              <ArrowUpRight />
              {{
                c.default.overrideBody != null
                  ? "Подмена ответа"
                  : mode(c) === "normal"
                    ? "Пример по контракту · зависит от данных"
                    : mode(c) === "happy"
                      ? "Шаблон Trivio · " + c.method
                      : "Ответ"
              }}
              <small>{{ c.default.type }}</small>
            </h4>
            <pre><template v-for="h in c.default.headers">{{h.name}}: {{/cookie|auth|token|key/i.test(h.name)?'•••':mask(h.value)}}{{'\n'}}</template>{{mask(outgoing(c)||'…')}}</pre>
          </div>
        </div>
        <p v-if="c.next">
          Разовый ответ · {{ labels[c.next.mode] }} · {{ status(c.next) }} ·
          {{ c.next.delay }} мс
        </p>
        <p v-for="r in c.rules">
          {{ r.name }} ·
          {{ r.when.map((w) => w.source + "." + w.field).join(" + ") }} →
          {{ labels[r.response.mode] }} {{ status(r.response) }}
        </p>
      </div>
    </div>
    <div class="empty" v-if="!items.length"><Search />Методов не найдено</div>
  </div>
</template>
