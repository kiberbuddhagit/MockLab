<script setup lang="ts">
import { computed, ref, watch, useId } from "vue";
import { providerExample, statuses, example, noBody } from "./response.mjs";
const emit = defineEmits(["changeMode"]);
const props = defineProps<{
  reply: any;
  modes: string[];
  labels: any;
  request?: string;
  success?: any;
  wide?: boolean;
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
function invalid(h) {
  return (
    !/^[a-zA-Z0-9!#$%&'*+.^_`|~-]+$/.test(h.name) ||
    /^(content-length|transfer-encoding|connection|keep-alive|upgrade|trailer|content-type)$/i.test(
      h.name,
    ) ||
    /[^\t\x20-\x7e]/.test(h.value)
  );
}
const codes = useId();
const mode = computed(() =>
  props.reply.mode === "normal" && props.profileHappy
    ? "happy"
    : props.reply.mode,
);
const network = computed(() => ["abort", "timeout"].includes(mode.value));
const direct = computed(() => ["static", "template"].includes(mode.value));
const html = computed(() => /^text\/html/i.test(props.reply.type));
const sample = ref("");
const drafts = new Map<string, { text: string; override: string | null }>();
watch(
  () => props.reply,
  () => drafts.clear(),
);
watch(
  () => props.method,
  async (method, _, cleanup) => {
    sample.value = "";
    drafts.clear();
    if (!method) return;
    const controller = new AbortController();
    cleanup(() => controller.abort());
    try {
      const res = await fetch(
        "/api/trivio/examples/" + encodeURIComponent(method),
        { signal: controller.signal },
      );
      if (res.ok) sample.value = JSON.stringify(await res.json(), null, 2);
    } catch {
      /* The preset can be fetched again when reopening the editor. */
    }
  },
  { immediate: true },
);
const body = computed(() => {
  const r = props.reply;
  if (direct.value) return r.body;
  return (
    r.overrideBody ??
    (mode.value === "happy" ? r.happyBody : null) ??
    providerExample(mode.value, props.method, sample.value)
  );
});
const overridden = computed(() => props.reply.overrideBody != null);
function key() {
  const r = props.reply;
  return JSON.stringify([r.mode, r.type, String(r.status)]);
}
function remember() {
  if (!network.value && (direct.value || sample.value || overridden.value))
    drafts.set(key(), {
      text: body.value,
      override: props.reply.overrideBody ?? null,
    });
}
function write(text: string) {
  const r = props.reply;
  if (direct.value) r.body = text;
  else if (mode.value === "happy" && !html.value && !overridden.value)
    r.happyBody = text;
  else r.overrideBody = text;
}
function choose(next: string) {
  remember();
  const r = props.reply;
  const previous = body.value;
  const wasNetwork = network.value;
  const wasDirect = direct.value;
  emit("changeMode");
  r.mode = next;
  if (network.value) return;
  if (wasNetwork) r.delay = 0;
  if (direct.value) {
    r.overrideBody = null;
    r.body = drafts.get(key())?.text ?? (wasNetwork ? r.body : previous);
  } else {
    r.overrideBody = null;
    r.type = "application/json";
    if (wasDirect || wasNetwork) r.status = 200;
    r.overrideBody = drafts.get(key())?.override ?? null;
  }
}
function reset() {
  drafts.clear();
  emit("changeMode");
  if (!props.method && props.success) {
    Object.assign(props.reply, JSON.parse(JSON.stringify(props.success)), {
      delay: 0,
      overrideBody: null,
      happyBody: null,
    });
    return;
  }
  Object.assign(props.reply, {
    mode: props.method ? "happy" : "static",
    type: "application/json",
    headers: [],
    delay: 0,
    body: '{\n  "ok": true\n}',
    status: 200,
    happyBody: null,
    overrideBody: null,
  });
}
function changeStatus(code: string) {
  const r = props.reply;
  remember();
  r.status = code;
  if (
    r.mode === "template" ||
    (!Object.hasOwn(statuses, code) && !drafts.has(key()))
  )
    return;
  const cached = drafts.get(key());
  if (cached != null) {
    if (direct.value) r.body = cached.text;
    else r.overrideBody = cached.override;
  } else if (code === "200" && !direct.value && !html.value)
    r.overrideBody = null;
  else if (direct.value) r.body = example(code, html.value);
  else r.overrideBody = example(code, html.value);
}
function format(asHtml: boolean) {
  if (
    asHtml === html.value &&
    (asHtml || props.reply.type === "application/json")
  )
    return;
  remember();
  const r = props.reply;
  if (asHtml && r.mode === "template") choose("static");
  r.type = asHtml ? "text/html; charset=utf-8" : "application/json";
  const cached = drafts.get(key());
  if (direct.value) r.body = cached?.text ?? example(r.status, asHtml);
  else if (cached) r.overrideBody = cached.override;
  else if (!asHtml && String(r.status) === "200") r.overrideBody = null;
  else r.overrideBody = example(r.status, asHtml);
}
function shortcut(status: number) {
  remember();
  const r = props.reply;
  emit("changeMode");
  const headers = (r.headers || []).filter(
    (h) => !/^(retry-after|location)$/i.test(h.name),
  );
  if (status === 503) headers.push({ name: "Retry-After", value: "-1" });
  if (status === 302)
    headers.push({
      name: "Location",
      value: "https://user:password@site.test/",
    });
  Object.assign(r, {
    mode: "static",
    status,
    delay: 0,
    headers,
    overrideBody: null,
    type: html.value ? "text/html; charset=utf-8" : "application/json",
  });
  r.body = status === 302 ? "" : example(status, html.value);
}
const invalidJson = computed(() => {
  if (
    mode.value !== "happy" ||
    overridden.value ||
    props.reply.happyBody == null
  )
    return false;
  try {
    const obj = JSON.parse(props.reply.happyBody);
    return !obj || typeof obj !== "object" || Array.isArray(obj);
  } catch {
    return true;
  }
});
</script>
<template>
  <div class="opts" :class="{ wide }">
    <section class="actions">
      <button class="restore" @click="reset">↺ Happy path</button>
      <slot />
    </section>
    <div class="behavior-pane">
      <label
        >Поведение сервера
        <select :value="reply.mode" @change="choose($event.target.value)">
          <optgroup v-if="method" label="Выполнить метод Trivio">
            <option
              v-for="m in modes.filter(
                (x) => !['static', 'template', 'abort', 'timeout'].includes(x),
              )"
              :value="m"
            >
              {{
                m === "normal" && profileHappy ? "Пример из профиля" : labels[m]
              }}
            </option>
          </optgroup>
          <optgroup label="Только ответ">
            <option value="static">Вернуть тело как есть</option>
            <option value="template">JSON-шаблон</option>
          </optgroup>
          <optgroup label="Без ответа">
            <option value="abort">Обрыв соединения</option>
            <option value="timeout">Таймаут</option>
          </optgroup>
        </select>
      </label>
      <small v-if="network"
        >HTTP-ответ не отправляется.
        {{
          mode === "timeout" ? "После задержки соединение закроется." : ""
        }}</small
      >
      <small v-else-if="direct"
        >Метод не выполняется. Данные и сессии остаются без изменений.</small
      >
      <small v-else-if="mode === 'happy'"
        >Пример Trivio · {{ method }}.
        {{
          method === "getSession"
            ? "Нужны логин и пароль. Без session_id сессия не создаётся."
            : "Сессия проверяется. Бизнес-данные не меняются."
        }}</small
      >
      <small v-else-if="mode === 'normal'"
        >Метод выполняется по данным стенда.
        {{
          overridden
            ? "После выполнения возвращается ваше тело."
            : "Показан пример из документации. Измените его, чтобы заменить фактическое тело ответа."
        }}</small
      >
      <small v-else
        >{{ labels[mode] }} ·
        {{
          overridden
            ? "Тело заменено вручную."
            : "Можно заменить тело, сохранив поведение."
        }}</small
      >
      <div v-if="request" class="incoming">
        <small>Пример запроса</small>
        <pre>{{ request }}</pre>
      </div>
      <section class="shortcuts">
        <small>Без выполнения метода</small>
        <button @click="shortcut(500)">HTTP 500</button>
        <button @click="shortcut(503)">503 · Retry-After: -1</button>
        <button @click="shortcut(302)">302 · URL с логином</button>
      </section>
    </div>
    <div v-if="!network" class="body-pane">
      <div class="response-row">
        <label
          >Статус HTTP
          <input
            type="text"
            :list="codes"
            :value="reply.status"
            @input="changeStatus($event.target.value)"
            placeholder="Пустой код"
            spellcheck="false"
          />
          <datalist :id="codes">
            <option v-for="(title, code) in statuses" :value="code">
              {{ title }}
            </option>
          </datalist>
        </label>
        <span>{{ statuses[reply.status] || "Как введено" }}</span>
        <section class="segments">
          <button :class="{ active: !html }" @click="format(false)">
            JSON
          </button>
          <button :class="{ active: html }" @click="format(true)">HTML</button>
        </section>
      </div>
      <small v-if="noBody(reply.status)"
        >Для этого статуса тело не отправляется.</small
      >
      <small v-if="Number(reply.status) === 302"
        >Проверьте Location. Клиент может перейти по этой ссылке.</small
      >
      <small v-if="!direct && Number(reply.status) >= 400"
        >Метод всё ещё выполняется. Для отказа до выполнения выберите «Вернуть
        тело как есть».</small
      >
      <label class="payload"
        >Тело ответа
        <textarea
          :value="body"
          :disabled="!direct && !sample && !overridden"
          @input="write($event.target.value)"
          rows="12"
          spellcheck="false"
          placeholder="Пустое тело"
        />
      </label>
      <small v-if="invalidJson" class="bad"
        >Для примера Trivio нужен JSON-объект. Произвольный текст можно
        отправить в режиме «Вернуть тело как есть».</small
      >
      <button
        v-if="!direct && overridden"
        @click="
          reply.overrideBody = null;
          reply.type = 'application/json';
        "
      >
        Убрать подмену тела
      </button>
      <details>
        <summary>Дополнительно · {{ reply.type }}</summary>
        <label>Content-Type<input v-model="reply.type" /></label>
        <small
          >Можно оставить статус пустым или ввести 2000. Для шаблона JSON
          используйте маркеры запроса.</small
        >
      </details>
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
    </div>
    <div v-else class="no-response">Нет HTTP-ответа · {{ labels[mode] }}</div>
  </div>
</template>
<style scoped>
.behavior-pane,
.body-pane {
  min-width: 0;
}
.no-response {
  text-align: center;
  color: #8c4c0a;
  align-self: center;
  background: #fff5e0;
  padding: 24px;
  border-radius: 10px;
}
@media (min-width: 960px) {
  .wide {
    display: grid;
    grid-template-columns: minmax(0, 4fr) minmax(0, 5fr);
    column-gap: 24px;
    padding: 18px;
  }
  .wide .actions {
    grid-column: 1/-1;
  }
  .wide .incoming {
    margin-top: 14px;
  }
  .wide .incoming pre {
    max-height: clamp(155px, 26vh, 345px);
  }
  .wide .payload textarea {
    height: clamp(230px, 39vh, 560px);
  }
}

.incoming pre {
  margin: 3px 0 12px;
  max-height: 88px;
  overflow: auto;
  resize: vertical;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  padding: 6px 10px;
  background: white;
  border-radius: 6px;
}
.actions,
.shortcuts {
  gap: 5px;
}
.restore {
  color: #4234bc;
  background: #e6e3ff;
}
.opts label {
  margin: 10px 0 4px;
}
.shortcuts {
  margin-top: 14px;
  border-top: 1px solid #dfe4ed;
  padding-top: 10px;
}
.shortcuts small {
  width: 100%;
}
.response-row {
  display: flex;
  align-items: end;
  gap: 10px;
  flex-wrap: wrap;
}
.response-row label {
  width: 105px;
}
.response-row > span {
  flex: 1;
  font-size: 13px;
  margin-bottom: 15px;
}
.response-row section {
  margin: 0 0 4px;
}
.payload textarea {
  font: 13px/1.5 monospace;
  min-height: 145px;
}
summary {
  cursor: pointer;
  font-size: 13px;
  color: #555985;
  padding: 8px 0;
}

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
