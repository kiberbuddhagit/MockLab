<script setup lang="ts">
import ResponseOptions from "./ResponseOptions.vue";
import { ref, computed } from "vue";
import Scenarios from "./Scenarios.vue";
import Journal from "./Journal.vue";
import Rules from "./Rules.vue";
const tabs = ["Команды", "Сессии", "Журнал", "Сервисы", "Данные", "Сценарии"];
const labels = {
  happy: "Happy path · Trivio",
  template: "JSON-шаблон",
  normal: "Штатный ответ",
  static: "Свой ответ",
  deny: "Ошибка входа",
  invalid: "Невалидный токен",
  once: "Одноразовый токен",
  abort: "Разрыв соединения",
  timeout: "Таймаут",
};
const state = ref<any>({
  services: [],
  commands: [],
  history: [],
  sessions: [],
});
const active = ref<any[]>([]),
  port = ref(8501),
  tab = ref(0),
  query = ref("");
const draft = ref<any>(),
  service = ref<any>(),
  adding = ref(false),
  offline = ref(false),
  message = ref("");
const addresses = ref<string[]>([]),
  host = ref("127.0.0.1");
const live = computed(() => active.value.find((s) => s.port === port.value));
const commands = computed(() =>
  state.value.commands.filter(
    (c) =>
      c.port === port.value &&
      (c.path + c.method + c.verb)
        .toLowerCase()
        .includes(query.value.toLowerCase()),
  ),
);
const logs = computed(() =>
  state.value.history.filter((e) => e.port === port.value),
);
const defaults = (mode = "static") => ({
  mode,
  status: 200,
  body: "{}",
  delay: 0,
  type: "application/json",
  ttl: 1800,
});
const selectedService = computed(() =>
  state.value.services.find((s) => s.port === port.value),
);
const isTrivio = computed(
  () =>
    state.value.services.find((s) => s.port === port.value)?.provider ===
    "trivio",
);
const sessions = computed(() =>
  state.value.sessions.filter((s) => s.port === port.value),
);
const builtin = (c) =>
  isTrivio.value &&
  c.path === "/api/clientapi/json" &&
  c.verb === "POST" &&
  (state.value.operations || []).includes(c.method);
function modes(c) {
  return [
    ...(builtin(c)
      ? [
          "normal",
          "happy",
          "invalid",
          ...(c.method === "getSession" ? ["deny", "once"] : []),
        ]
      : []),
    "static",
    "template",
    "abort",
    "timeout",
  ];
}
let ticket = 0;
async function refresh() {
  const n = ++ticket;
  try {
    const data = await (await fetch("/api/state")).json();
    if (n === ticket) {
      addresses.value = data.addresses;
      state.value = data.state;
      active.value = data.active;
      offline.value = false;
    }
  } catch {
    offline.value = true;
  }
}
refresh();
setInterval(refresh, 2000);
function close() {
  imported.value = draft.value = service.value = null;
  message.value = "";
}
async function post(path: string, body?: any, quick = false) {
  try {
    const res = await fetch("/api/" + path, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-MockLab": "1" },
      body: JSON.stringify(body),
    });
    if (!res.ok) throw Error();
    close();
    if (path.startsWith("data/")) message.value = "Данные сохранены";
    if (quick)
      message.value =
        "Режим профиля изменён сразу. Он применяется к штатным ответам без изменения правил.";
    else if (path === "services" || path === "profile")
      message.value =
        "Настройки сохранены. Для изменения портов перезапустите MockLab.";
    await refresh();
  } catch {
    message.value =
      "Не удалось применить. Проверьте заголовки, JSON ответа, уникальность команды и соединение.";
  }
}
function edit(c?: any) {
  adding.value = !c;
  draft.value = c
    ? JSON.parse(JSON.stringify(c))
    : {
        port: port.value,
        verb: "GET",
        path: "/",
        method: "",
        default: defaults(),
      };
}
function preset(mode: string) {
  draft.value.default =
    mode === "500"
      ? {
          ...defaults(),
          status: 500,
          body: '{"error":"Internal Server Error"}',
        }
      : defaults(mode);
}
const dataText = ref(""),
  imported = ref<any>();
async function profile() {
  return (await fetch("/api/profile/" + port.value)).json();
}
async function loadData() {
  const p = await profile();
  if (p.service.port === port.value)
    dataText.value = JSON.stringify(p.data, null, 2);
}
async function download() {
  const p = await profile();
  const a = document.createElement("a");
  a.href = URL.createObjectURL(
    new Blob([JSON.stringify(p, null, 2)], { type: "application/json" }),
  );
  a.download = "MockLab-" + p.service.port + ".json";
  a.click();
  URL.revokeObjectURL(a.href);
}
async function upload(e) {
  const file = e.target.files[0];
  e.target.value = "";
  if (!file) return;
  try {
    const p = JSON.parse(await file.text());
    if (!p.service || !Array.isArray(p.commands) || p.version !== 1)
      throw Error();
    imported.value = p;
    adding.value = true;
    service.value = {
      ...p.service,
      port: Math.max(...state.value.services.map((s) => s.port)) + 1,
      lan: false,
      routeHost: "",
    };
  } catch {
    message.value = "Некорректный профиль";
  }
}
function saveData() {
  try {
    post("data/" + port.value, JSON.parse(dataText.value));
  } catch {
    message.value = "Нужен корректный JSON-объект";
  }
}
function copy(c) {
  const url =
    "http://" +
    (live.value?.lan ? host.value : "127.0.0.1") +
    ":" +
    port.value +
    c.path;
  navigator.clipboard.writeText(url).then(
    () => (message.value = "Скопировано " + url),
    () => (message.value = url),
  );
}
</script>
<template>
  <header>
    <b>◩　MockLab</b
    ><select
      v-model="port"
      @change="
        close();
        if (tab === 4) loadData();
      "
    >
      <option v-for="s in state.services" :value="s.port">
        {{ s.name }}　:{{ s.port }}
      </option>
    </select>
    <span :class="{ bad: offline || !live }"
      >●　{{
        offline
          ? "Нет связи"
          : live
            ? live.lan
              ? "Доступен в сети"
              : "Локально"
            : "Остановлен"
      }}</span
    >
    <button
      @click="
        tab = 3;
        close();
      "
    >
      Настройки
    </button>
  </header>
  <main>
    <nav>
      <button
        v-for="(t, i) in tabs"
        :class="{ on: i === tab }"
        @click="
          tab = i;
          close();
          if (i === 4) loadData();
        "
      >
        {{ t }}
      </button>
    </nav>
    <section>
      <h1>{{ tabs[tab] }}</h1>
      <select
        v-if="!tab && live?.lan"
        v-model="host"
        title="Адрес для копирования"
      >
        <option>127.0.0.1</option>
        <option v-for="ip in addresses">{{ ip }}</option>
      </select>
      <input
        v-if="!tab"
        v-model="query"
        placeholder="Поиск по имени или пути"
      />
      <label
        v-if="!tab && isTrivio"
        title="Примеры вместо стандартного поведения. Условия и разовые ответы сохраняются."
        ><input
          type="checkbox"
          :checked="selectedService.happyPath"
          @change="
            post(
              'services',
              { ...selectedService, happyPath: $event.target.checked },
              true,
            )
          "
        />
        Happy path для профиля</label
      >
      <button v-if="!tab" class="primary" @click="edit()">＋ Команда</button>
      <button
        v-if="tab === 3"
        class="primary"
        @click="
          service = {
            provider: 'http',
            name: 'HTTP',
            port: Math.max(...state.services.map((s) => s.port)) + 1,
            enabled: true,
            lan: false,
            routeHost: '',
          };
          adding = true;
        "
      >
        ＋ Сервис
      </button>
      <button v-if="tab === 1" @click="post('revoke/*?port=' + port)">
        Отозвать все
      </button>
    </section>
    <p v-if="message" @click="message = ''">{{ message }} ×</p>
    <table v-if="!tab">
      <thead>
        <tr>
          <th>Команда</th>
          <th>Постоянный ответ</th>
          <th>Следующий вызов</th>
          <th>URL</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="c in commands" :key="c.key">
          <td @click="edit(c)">
            <strong>{{ c.method || c.path }}</strong
            ><small v-if="c.rules?.length"
              >Условных правил · {{ c.rules.length }}</small
            ><small>{{ c.verb }} {{ c.path }}</small>
          </td>
          <td>
            <select
              :value="c.default.mode"
              @change="
                post('commands/save', {
                  ...c,
                  default: { ...c.default, mode: $event.target.value },
                })
              "
            >
              <option v-for="m in modes(c)" :value="m">
                {{
                  m === "normal" && selectedService.happyPath
                    ? "Штатный · Happy path"
                    : labels[m]
                }}
              </option>
            </select>
            <small
              >{{
                c.default.mode === "static"
                  ? "HTTP " + c.default.status + " · "
                  : ""
              }}{{ c.default.delay }} мс</small
            >
          </td>
          <td>
            <em v-if="c.next"
              >{{ labels[c.next.mode] }}
              {{ c.next.mode === "static" ? c.next.status : "" }}</em
            ><span v-else>—</span>
          </td>
          <td>
            <button @click="copy(c)">Копировать</button>
            <button @click="edit(c)">Изменить</button>
          </td>
        </tr>
      </tbody>
    </table>
    <template v-if="tab === 1"
      ><p>
        {{ isTrivio ? "Trivio" : "HTTP" }} · {{ port }} ·
        {{ sessions.length }} активных сессий
      </p>
      <article v-for="s in sessions">
        <b>{{ s.login }}</b
        ><code>{{ s.token }}</code> до
        {{ new Date(s.expires).toLocaleTimeString() }} ·
        {{ s.once ? "одноразовая" : s.calls + " выз." }}
        <button @click="post('revoke/' + s.token + '?port=' + port)">
          Отозвать
        </button>
      </article></template
    >
    <Scenarios
      v-if="tab === 5"
      :key="port"
      :port="port"
      :state="state"
      :labels="labels"
      :modes="modes"
      @refresh="refresh"
    />
    <Journal
      v-if="tab === 2"
      :key="port"
      :port="port"
      :logs="logs"
      @refresh="refresh"
    />
    <template v-if="tab === 4">
      <p>
        Коллекции хранятся в SQLite. Шаблон может читать их через data.
        Используйте синтетические данные.
      </p>
      <p v-if="isTrivio">
        Для полной замены профиля и проверки обязательных полей добавьте
        "strictUsers": true. Массивы countries и groups заменяют соответствующие
        справочники Trivio. Удалите ключ для возврата к встроенному ответу.
      </p>
      <textarea style="width: 100%" rows="14" v-model="dataText"></textarea>
      <button class="primary" @click="saveData">Сохранить данные</button>
      <button @click="loadData">Перечитать</button></template
    >
    <template v-if="tab === 3"
      ><section>
        <button @click="download">Экспорт профиля :{{ port }}</button>
        <label
          >Импорт на новый порт
          <input type="file" accept=".json" @change="upload"
        /></label>
      </section>
      <p>
        Экспорт содержит команды и данные выбранного порта. Проверьте содержимое
        перед передачей.
      </p>
      <p>
        Порты и сетевой доступ применяются после перезапуска. Панель остаётся
        локальной.
      </p>
      <article v-for="s in state.services">
        <b>{{ s.name }} · {{ s.provider }}</b> :{{ s.port }} ·
        {{ s.enabled ? (s.lan ? "LAN" : "Локально") : "Выключен" }}
        <button
          @click="
            service = { ...s };
            adding = false;
          "
        >
          Настроить
        </button>
      </article></template
    >
  </main>
  <div class="shade" v-if="draft || service" @click.self="close">
    <aside>
      <button style="float: right" @click="close">✕</button>
      <template v-if="draft"
        ><h2>{{ adding ? "Новая команда" : draft.method || draft.path }}</h2>
        <template v-if="adding">
          <label>HTTP-метод<input v-model="draft.verb" /></label>
          <label>Путь<input v-model="draft.path" /></label>
          <label
            >Поле method в JSON (необязательно)<input
              v-model="draft.method" /></label
        ></template>
        <label
          >Поведение<select v-model="draft.default.mode">
            <option v-for="m in modes(draft)" :value="m">
              {{ labels[m] }}
            </option>
          </select></label
        >
        <button @click="preset('500')">HTTP 500</button>
        <button v-if="builtin(draft)" @click="preset('normal')">
          Сбросить
        </button>
        <template v-if="['static', 'template'].includes(draft.default.mode)">
          <label
            >Статус HTTP<input type="number" v-model="draft.default.status"
          /></label>
          <label>Content-Type<input v-model="draft.default.type" /></label>
          <label
            >Тело ответа<textarea
              rows="7"
              v-model="draft.default.body"
            /></label
        ></template>
        <ResponseOptions
          :reply="draft.default"
          :method="builtin(draft) ? draft.method : undefined"
          :profileHappy="builtin(draft) && selectedService.happyPath"
        />
        <label v-if="draft.method === 'getSession'"
          >Срок сессии, с<input type="number" v-model="draft.default.ttl"
        /></label>
        <label
          >Задержка, мс (для таймаута 0 означает 60 с)<input
            type="number"
            v-model="draft.default.delay"
        /></label>
        <Rules :cmd="draft" :modes="modes(draft)" :labels="labels" />
        <p v-if="draft.default.mode === 'template'" v-pre>
          JSON-шаблон · {"id":"{{ body.id }}","items":"{{
            data.items
          }}","key":"{{ header.X - Test }}"} · Также query, xml, guid, now.
          Подстановка целого значения сохраняет тип.
        </p>
        <button
          class="primary"
          @click="post('commands/' + (adding ? 'add' : 'save'), draft)"
        >
          Сохранить
        </button>
        <button v-if="!adding" @click="post('commands/next', draft)">
          Только один раз
        </button>
        <button
          v-if="!adding && !builtin(draft)"
          @click="post('commands/delete', draft)"
        >
          Удалить
        </button>
        <p>Сохранение постоянного ответа отменяет разовое правило.</p>
      </template>
      <template v-else
        ><h2>Сервис</h2>
        <label
          >Профиль<select
            :disabled="!adding || !!imported"
            v-model="service.provider"
          >
            <option value="http">HTTP</option>
            <option value="trivio">Trivio Client API</option>
          </select></label
        >
        <label>Название<input v-model="service.name" /></label>
        <label
          >Порт<input :disabled="!adding" type="number" v-model="service.port"
        /></label>
        <label v-if="service.provider === 'trivio'"
          ><input type="checkbox" v-model="service.happyPath" /> Happy path для
          штатных ответов</label
        >
        <label v-if="service.provider === 'trivio' && !imported"
          >route_host (по умолчанию из Host)<input v-model="service.routeHost"
        /></label>
        <label
          ><input type="checkbox" v-model="service.enabled" /> Запускать</label
        >
        <label
          ><input type="checkbox" v-model="service.lan" /> Открыть в локальной
          сети</label
        >
        <p>
          HTTP без авторизации. Используйте изолированную сеть и вымышленные
          данные.
        </p>
        <button
          class="primary"
          :disabled="
            adding && state.services.some((s) => s.port === service.port)
          "
          @click="
            imported
              ? post('profile', { ...imported, service })
              : post('services', service)
          "
        >
          Сохранить
        </button></template
      >
      <p class="bad">{{ message }}</p>
    </aside>
  </div>
</template>
<style>
:root {
  font: 15px system-ui;
  color: #19283b;
  background: #f4f6fa;
}
* {
  box-sizing: border-box;
}
header,
section,
article,
nav {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}
header {
  background: #12243a;
  color: white;
  padding: 18px 5%;
}
header b {
  font-size: 21px;
  margin-right: 3vw;
}
header span {
  color: #65dfbd;
  margin-right: auto;
}
main {
  width: 90%;
  max-width: 1180px;
  margin: auto;
  overflow: auto;
  padding-bottom: 30px;
}
nav {
  border-bottom: 1px solid #d6dee7;
  margin: 24px 0;
}
nav button {
  background: none;
  border: none;
  border-radius: 0;
  padding: 14px;
}
.on {
  box-shadow: inset 0 -3px #087968;
  color: #087968;
}
h1,
article b {
  margin-right: auto;
}
button,
select,
input,
textarea {
  font: inherit;
  color: inherit;
  background: white;
  border: 1px solid #d5dfe9;
  border-radius: 7px;
  padding: 9px 13px;
  color: #253851;
}
button,
select,
strong {
  cursor: pointer;
  font-weight: 550;
}
button:hover,
strong:hover {
  color: #00977d;
  background: #eefbf7;
}
.primary {
  background: #087968;
  color: white;
  border-color: #087968;
}
table,
article {
  background: white;
  border-radius: 10px;
  width: 100%;
  border-spacing: 0;
}
article,
td,
th {
  padding: 18px;
  border-bottom: 1px solid #edf1f7;
  text-align: left;
}
th,
small,
p {
  color: #607189;
  font-weight: 450;
}
small {
  display: block;
  margin-top: 6px;
}
em,
.bad {
  color: #da7041;
}
.shade {
  position: fixed;
  inset: 0;
  background: #14284160;
}
aside {
  margin-left: auto;
  background: white;
  width: min(580px, 100%);
  height: 100%;
  overflow: auto;
  padding: 28px;
}
label {
  display: block;
  margin: 20px 0;
}
label :is(input:not([type="checkbox"]), textarea, select) {
  display: block;
  width: 100%;
  margin-top: 5px;
}
textarea,
code {
  font: 14px monospace;
}
aside button {
  margin: 3px;
}
</style>
