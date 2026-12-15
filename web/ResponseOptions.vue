<script setup lang="ts">
import { computed, ref, watch, useId } from "vue";
const emit = defineEmits(["changeMode"]);
const props = defineProps<{
  reply: any;
  method?: string;
  profileHappy?: boolean;
}>();
const names = [
  "Retry-After",
  "Location",
  "Cache-Control",
  "ETag",
  "Expires",
  "Last-Modified",
  "WWW-Authenticate",
  "Set-Cookie",
  "Date",
  "Server",
  "Content-Disposition",
  "Content-Language",
  "Vary",
  "Allow",
  "Access-Control-Allow-Origin",
  "X-Request-ID",
  "X-RateLimit-Limit",
  "X-RateLimit-Remaining",
  "X-RateLimit-Reset",
];
const list = useId();
function add(name = "", value = "") {
  (props.reply.headers ??= []).push({ name, value });
}
function unavailable() {
  emit("changeMode");
  const r = props.reply;
  Object.assign(r, {
    mode: "static",
    status: 503,
    type: "application/json",
    body: '{"error":"Service Unavailable"}',
    headers: [{ name: "Retry-After", value: "-1" }],
    delay: 0,
  });
}
function invalid(h) {
  return (
    !/^[a-zA-Z0-9!#$%&'*+.^_`|~-]+$/.test(h.name) ||
    /^(content-length|transfer-encoding|connection|keep-alive|upgrade|trailer|content-type)$/i.test(
      h.name,
    ) ||
    /[^\t\x20-\x7e]/.test(h.value)
  );
}
const showing = computed(
  () =>
    props.reply.mode === "happy" ||
    (props.reply.mode === "normal" && props.profileHappy),
);
const sample = ref("");
watch(
  () => (showing.value ? props.method : null),
  async (method, _, cleanup) => {
    sample.value = "";
    if (!method) return;
    let valid = true;
    cleanup(() => (valid = false));
    const r = await fetch("/api/trivio/examples/" + encodeURIComponent(method));
    if (r.ok) {
      const text = JSON.stringify(await r.json(), null, 2);
      if (valid) sample.value = text;
    }
  },
  { immediate: true },
);
const invalidJson = computed(() => {
  if (props.reply.happyBody == null) return false;
  try {
    const obj = JSON.parse(props.reply.happyBody);
    return !obj || typeof obj !== "object" || Array.isArray(obj);
  } catch {
    return true;
  }
});
</script>
<template>
  <div class="opts">
    <label v-if="!['abort', 'timeout'].includes(reply.mode)">
      Статус HTTP
      <input type="text" v-model="reply.status" placeholder="Пустой код" spellcheck="false" />
      <small>Передаётся как есть. Можно ввести 2000 или оставить пустым.</small>
    </label>
    <button @click="unavailable">503 · Retry-After: -1</button>
    <button
      v-if="method && !showing"
      @click="
        reply.mode = 'happy'; reply.status = 200;
        emit('changeMode');
      "
    >
      Happy path
    </button>
    <template v-if="showing">
      <p>
        Happy path · {{ method }} · {{ reply.happyBody == null ? 'пример из контракта' : 'ваш JSON' }}.
        {{ method === 'getSession' ? 'Нужны логин и пароль. Без session_id сессия не создаётся.' : 'Нужна активная сессия. Данные стенда не меняются.' }}
      </p>
      <small
        v-pre>Заменяются только маркеры в двойных скобках, например {{body.id}}. Удалённые поля не возвращаются.</small
      >
      <textarea
        aria-label="Пример ответа Trivio"
        :value="reply.happyBody ?? sample"
        rows="14"
        spellcheck="false"
        :disabled="!sample"
        @input="reply.happyBody = $event.target.value"
      />
      <p v-if="invalidJson" class="bad">Нужен JSON-объект.</p>
      <button
        @click="reply.happyBody = null"
        :disabled="reply.happyBody == null"
      >
        Вернуть пример Trivio
      </button>
    </template>
    <template v-if="!['abort', 'timeout'].includes(reply.mode)">
      <h4>Заголовки ответа</h4>
      <datalist :id="list">
        <option v-for="name in names" :value="name" />
      </datalist>
      <div class="pair" v-for="(h, i) in reply.headers" :key="i">
        <input
          v-model.trim="h.name"
          :list="list"
          aria-label="Название заголовка"
          placeholder="Название"
        />
        <input
          v-model="h.value"
          aria-label="Значение заголовка"
          placeholder="Значение"
        />
        <button @click="reply.headers.splice(i, 1)" title="Удалить заголовок">
          ×
        </button>
        <small v-if="invalid(h)" class="bad"
          >Проверьте имя и значение ASCII. Content-Type задаётся отдельно,
          длиной и соединением управляет сервер.</small
        >
      </div>
      <button @click="add()">＋ Заголовок</button>
      <button @click="add('Retry-After', '30')">＋ Retry-After</button>
    </template>
  </div>
</template>
<style scoped>
.opts {
  margin: 12px 0;
  padding: 12px;
  background: #f4f7fb;
  border-radius: 10px;
}
h4 {
  margin: 12px 0 6px;
}
.pair {
  display: grid;
  grid-template-columns: minmax(0, 4fr) minmax(0, 5fr) auto;
  gap: 6px;
  margin-bottom: 6px;
}
.pair input {
  min-width: 0;
  padding: 7px;
}
.pair small {
  grid-column: 1/-1;
}
.opts textarea {
  width: 100%;
  margin-top: 10px;
  line-height: 1.5;
}
.opts button {
  font-size: 14px;
}
</style>
