<script setup lang="ts">
import ResponseOptions from "./ResponseOptions.vue";
import { ref, computed, watch } from "vue";
import Scenarios from "./Scenarios.vue";
import Journal from "./Journal.vue";
import Rules from "./Rules.vue";
import {
  FlaskConical,
  Layers3,
  Download,
  Upload,
  History,
  Plus,
  Search,
  Database,
  Workflow,
  KeyRound,
  Globe,
  FileCode2,
  X,
  Copy,
  ArrowLeft,
  Settings2,
} from "lucide-vue-next";
import MethodList from "./MethodList.vue";
import Choose from "./choose.vue";
import ImportSpec from "./Import.vue";
import Fixtures from "./Fixtures.vue";
import requests from "./requests.json";
import { verbs, pretty } from "./openapi.mjs";
import "./theme.css";
const tabs = ["Методы", "Сессии", "История", "Профили", "Данные", "Сценарии"];
const menu = [
  [0, Layers3],
  [5, Workflow],
  [1, KeyRound],
  [4, Database],
  [3, Settings2],
];
const layer = ref(""),
  editor = ref(0),
  original = ref(""),
  files = ref();
const all = computed(() =>
  state.value.commands.filter((c) => c.port === port.value),
);
const temporary = ref(false),
  adminOnly = ref(false),
  checking = ref(false),
  changing = ref(false);
const result = ref<{ ok: boolean; message: string }>();
const hosts = ref<string[]>([]),
  external = ref(false);
const machine = ref(""),
  fingerprint = ref(""),
  scheme = ref("https");
const baseUrl = computed(() => {
  const s = live.value || selectedService.value;
  const host = s?.lan ? s.hostName || machine.value : "localhost";
  return (
    scheme.value +
    "://" +
    host +
    ":" +
    (scheme.value === "https" ? s?.tlsPort : port.value)
  );
});
async function checkAddress() {
  const url = baseUrl.value;
  checking.value = true;
  try {
    const res = await fetch(
      "/api/network/" + port.value + "?tls=" + (scheme.value === "https"),
      { method: "POST", headers: { "X-MockLab": "1" } },
    );
    const data = await res.json();
    if (url === baseUrl.value) result.value = data;
  } catch {
    result.value = { ok: false, message: "Не удалось выполнить проверку." };
  } finally {
    checking.value = false;
  }
}
async function toggleLan() {
  const s = selectedService.value;
  if (
    !s.lan &&
    !confirm(
      "Открыть " +
        s.name +
        " в сети по HTTPS на порту " +
        s.tlsPort +
        " и HTTP на " +
        s.port +
        "? Используйте только тестовые данные.",
    )
  )
    return;
  changing.value = true;
  try {
    await post("services", { ...s, lan: !s.lan });
  } finally {
    changing.value = false;
  }
}
function go(i) {
  close();
  tab.value = i;
  if (i === 4) loadData();
}
function changeProfile() {
  localStorage.setItem("port", String(port.value));
  query.value = "";
  scheme.value = "https";
  go(0);
}
function createService() {
  service.value = {
    provider: "http",
    name: "",
    port: Math.max(...state.value.services.map((s) => s.port)) + 1,
    enabled: true,
    lan: false,
    routeHost: "",
  };
  adding.value = true;
}
function fromTrivio(method) {
  edit();
  let path = "/api/clientapi/json";
  const conflict = (p) =>
    all.value.some(
      (c) => c.verb === "POST" && c.method === method && c.path === p,
    );
  for (let n = 2; conflict(path); n++) path = "/api/clientapi/json/" + n;
  Object.assign(draft.value, {
    verb: "POST",
    path,
    method,
    trivioContract: true,
    requestExample: pretty(requests[method]),
    default: defaults("happy"),
  });
}
function saveCommand() {
  const c = draft.value;
  if (!c.path.startsWith("/") || /[?#\s]/.test(c.path)) {
    message.value = "Укажите путь без домена, пробелов и параметров запроса.";
    return;
  }
  if (
    all.value.some(
      (x) =>
        x.key !== original.value &&
        x.verb === c.verb &&
        x.path === c.path &&
        x.method === c.method,
    )
  ) {
    message.value = "Этот маршрут уже занят. Измените путь или глагол.";
    return;
  }
  if (adding.value) post("commands/add", c);
  else post("replace", { original: original.value, command: c });
}
function importedRoutes(n) {
  close();
  query.value = "";
  refresh();
  message.value = "Добавлено методов · " + n;
}

const labels = {
  happy: "Пример Trivio",
  template: "JSON-шаблон",
  normal: "По данным профиля",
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
  port = ref(Number(localStorage.getItem("port")) || 8501),
  tab = ref(0),
  query = ref("");
const draft = ref<any>(),
  service = ref<any>(),
  adding = ref(false),
  offline = ref(false),
  message = ref("");

const live = computed(() => active.value.find((s) => s.port === port.value));
const commands = computed(() =>
  state.value.commands.filter(
    (c) =>
      c.port === port.value &&
      (c.path + c.method + c.verb + (c.title || ""))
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
  (c.trivioContract || (isTrivio.value && c.path === "/api/clientapi/json")) &&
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
watch([baseUrl, fingerprint, port], () => (result.value = undefined));
let ticket = 0;
async function refresh() {
  const n = ++ticket;
  try {
    const data = await (await fetch("/api/state")).json();
    if (n === ticket) {
      temporary.value = data.temporary;
      adminOnly.value = data.adminOnly;
      machine.value = data.machine;
      hosts.value = data.hosts;
      external.value = data.external;
      fingerprint.value = data.fingerprint;
      state.value = data.state;
      if (!data.state.services.some((s) => s.port === port.value))
        port.value = data.state.services[0].port;
      active.value = data.active;
      offline.value = false;
    }
  } catch {
    offline.value = true;
  }
}
refresh();
setInterval(refresh, 2000);
async function renew() {
  if (
    !confirm(
      "Перевыпустить сертификат всех профилей? Для новых подключений потребуется заново настроить доверие в RX.",
    )
  )
    return;
  await post("certificate/renew");
}
function close() {
  layer.value = "";
  editor.value = 0;
  original.value = "";
  imported.value = draft.value = service.value = null;
  message.value = "";
}
async function post(path: string, body?: any) {
  try {
    const res = await fetch("/api/" + path, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-MockLab": "1" },
      body: JSON.stringify(body),
    });
    if (res.status === 409 && path === "services") {
      message.value = await res.json();
      await refresh();
      return;
    }
    if (!res.ok) throw Error();
    const previous = fingerprint.value;
    const switchTo = adding.value && service.value ? service.value.port : null;
    close();
    if (path === "certificate/renew")
      message.value = "Сертификат обновлён. Скачайте новый файл для RX.";
    if (path.startsWith("data/")) message.value = "Данные сохранены";
    await refresh();
    if (switchTo) {
      port.value = switchTo;
      changeProfile();
    }
    if (path === "services" || path === "profile")
      message.value = adminOnly.value
        ? "Сохранено. Запустите без --admin-only для доступа к методам."
        : previous !== fingerprint.value
          ? "Адрес изменён. Обновите доверие к новому сертификату в RX."
          : "Профиль сохранён. " +
            (live.value ? baseUrl.value : "Сервер выключен.");
    if (path === "commands/add") query.value = "";
  } catch {
    message.value =
      path === "services" || path === "profile"
        ? "Проверьте DNS-имя, формат route_host и занятость портов HTTP и HTTPS."
        : "Не удалось применить. Проверьте JSON, заголовки и путь. Нельзя менять маршрут или удалять метод, используемый в сценарии.";
  }
}
function edit(c?: any) {
  close();
  if (c) editor.value = 1;
  adding.value = !c;
  original.value = c?.key || "";
  draft.value = c
    ? {
        ...JSON.parse(JSON.stringify(c)),
        trivioContract: builtin(c),
        success: builtin(c)
          ? null
          : (c.success ??
            (["static", "template"].includes(c.default.mode) &&
            /^2[0-9]{2}$/.test(String(c.default.status))
              ? JSON.parse(JSON.stringify(c.default))
              : null)),
        requestExample:
          c.requestExample ?? (builtin(c) ? pretty(requests[c.method]) : null),
      }
    : {
        port: port.value,
        verb: "GET",
        path: "/",
        method: "",
        default: defaults(),
      };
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
  close();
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
      hostName: "",
      httpsPort: null,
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
  const url = baseUrl.value + c.path;
  navigator.clipboard.writeText(url).then(
    () => (message.value = "Скопировано " + url),
    () => (message.value = url),
  );
}

function remove() {
  if (confirm("Удалить метод из профиля?"))
    post(
      "commands/delete",
      all.value.find((c) => c.key === original.value),
    );
}
</script>
<template>
  <header>
    <div class="inline brand">
      <span><FlaskConical /></span>MockLab
    </div>
    <div class="inline profiles">
      <select aria-label="Профиль" v-model="port" @change="changeProfile">
        <option v-for="s in state.services" :value="s.port">
          {{ s.name }} · {{ s.port }}
        </option>
      </select>
      <button
        class="icon"
        title="Сохранить профиль"
        aria-label="Сохранить профиль"
        @click="download"
      >
        <Download />
      </button>
      <button
        class="icon"
        title="Загрузить профиль"
        aria-label="Загрузить профиль"
        @click="files.click()"
      >
        <Upload />
      </button>
      <input hidden type="file" accept=".json" ref="files" @change="upload" />
    </div>
    <div class="inline health">
      <span :class="{ down: offline || !live }"
        ><i />{{
          offline ? "Нет связи" : live ? "Работает" : "Порт закрыт"
        }}</span
      >
      <button
        aria-label="История"
        class="history"
        :class="{ active: tab === 2 }"
        @click="go(2)"
      >
        <History /> История <b>{{ logs.length }}</b>
      </button>
    </div>
  </header>
  <main>
    <nav>
      <button
        v-for="[i, icon] in menu"
        :class="{ on: tab === i }"
        @click="go(i)"
      >
        <component :is="icon" />{{ tabs[i] }}
      </button>
    </nav>
    <p v-if="temporary" class="notice">
      Данные во временной папке. При запуске из архива вы можете потерять
      настройки и сертификат. Распакуйте MockLab в постоянную папку.
    </p>
    <section class="topline">
      <div>
        <h1>
          {{ tabs[tab] }} <span v-if="tab === 0">{{ all.length }}</span>
        </h1>
        <div v-if="!tab && live" class="inline endpoint">
          <Globe />{{ live?.lan ? "Сеть" : "Локально"
          }}<select v-model="scheme" aria-label="Протокол для копирования">
            <option value="https">HTTPS</option>
            <option value="http">HTTP</option>
          </select>
          <code>{{ baseUrl }}</code
          ><button
            class="icon"
            title="Копировать адрес"
            @click="copy({ path: '' })"
          >
            <Copy />
          </button>
          <button :disabled="checking" @click="checkAddress">
            {{ checking ? "Проверяем…" : "Проверить адрес" }}
          </button>
        </div>
        <p v-else-if="!tab && selectedService" class="bad">
          {{
            adminOnly
              ? "Запущена только панель управления"
              : "Профиль не запущен. Проверьте настройки и доступность портов."
          }}
        </p>
        <small v-if="!tab && result" :class="{ bad: !result.ok }">{{
          result.message
        }}</small>
      </div>
      <div class="inline" v-if="!tab">
        <button @click="layer = 'openapi'"><FileCode2 /> OpenAPI</button>
        <button class="primary large" @click="layer = 'choose'">
          <Plus />Добавить метод
        </button>
      </div>
      <button v-if="tab === 3" class="primary" @click="createService">
        <Plus /> Новый профиль
      </button>
      <button v-if="tab === 1" @click="post('revoke/*?port=' + port)">
        Отозвать все
      </button>
      <button v-if="tab === 2" @click="go(0)"><ArrowLeft />К методам</button>
    </section>
    <p
      v-if="message && !draft && !service"
      class="notice"
      @click="message = ''"
    >
      {{ message }} ×
    </p>
    <template v-if="!tab">
      <section class="toolbar">
        <div class="find">
          <Search /><input placeholder="Найти метод или путь" v-model="query" />
        </div>
        <label v-if="live" class="switch">
          <input
            type="checkbox"
            :checked="live.lan"
            :disabled="changing"
            @click.prevent="toggleLan"
          />
          <span /> {{ changing ? "Подключаем…" : "Доступ по сети" }}
        </label>
      </section>
      <p v-if="live && !live.lan">
        Только на этом компьютере. Для RX на другой машине включите доступ по
        сети и скопируйте адрес с портом.
      </p>
      <p v-if="isTrivio && selectedService.happyPath">
        В профиле включены примеры вместо ответов по данным стенда.
      </p>
      <MethodList
        :key="port"
        :items="commands"
        :logs="logs"
        :labels="labels"
        :builtin="builtin"
        :happy="selectedService?.happyPath"
        :base="live ? baseUrl : null"
        @edit="edit"
        @copy="copy"
      />
    </template>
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
        <button @click="download">Сохранить профиль :{{ port }}</button>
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
        Порты и сетевой доступ применяются при сохранении. Панель остаётся
        локальной.
      </p>
      <h3>HTTPS · {{ machine }}</h3>
      <p>
        {{ external ? "Внешний сертификат" : "Самоподписанный сертификат" }} ·
        {{ hosts.join(", ") }}
      </p>
      <p style="overflow-wrap: anywhere">SHA-256 · {{ fingerprint }}</p>
      <section>
        <a href="/api/certificate" download>Скачать MockLab.cer</a>
        <button v-if="!external" @click="renew">
          Создать заново для текущих адресов
        </button>
      </section>
      <p>
        Сертификат общий для всех профилей. При добавлении нового имени
        самоподписанный сертификат обновится автоматически.
      </p>
      <article v-for="s in state.services">
        <b>{{ s.name }} · {{ s.provider }}</b> HTTP :{{ s.port }} · HTTPS :{{
          s.tlsPort
        }}
        ·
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
  <div class="shade" v-if="draft || service || layer" @click.self="close">
    <aside :class="{ expandedEditor: draft && editor === 1 }">
      <button
        style="float: right"
        class="icon"
        aria-label="Закрыть"
        @click="close"
      >
        <X />
      </button>
      <Choose
        v-if="layer === 'choose'"
        :methods="state.operations"
        :commands="all"
        @custom="edit()"
        @trivio="fromTrivio"
        @openapi="layer = 'openapi'"
      />
      <ImportSpec
        v-else-if="layer === 'openapi'"
        :port="port"
        :commands="all"
        @done="importedRoutes"
      />
      <template v-else-if="draft"
        ><h2>
          {{
            adding ? "Новый метод" : draft.title || draft.method || draft.path
          }}
        </h2>
        <section class="segments">
          <button
            v-for="(t, i) in ['Запрос', 'Ответ', 'Правила']"
            :class="{ active: i === editor }"
            @click="editor = i"
          >
            {{ t }}
          </button>
        </section>
        <div v-show="editor === 0">
          <label
            >Название<input
              placeholder="Например, список сотрудников"
              v-model="draft.title"
          /></label>
          <div class="inline">
            <label
              >Глагол<select v-model="draft.verb">
                <option v-for="v in verbs">{{ v }}</option>
              </select></label
            >
            <label class="grow"
              >Путь<input v-model="draft.path" placeholder="/users/{id}"
            /></label>
          </div>
          <label
            >Поле method в JSON<input
              :disabled="draft.trivioContract"
              v-model="draft.method"
              placeholder="Необязательно"
          /></label>
          <label
            >Пример запроса<textarea
              rows="10"
              v-model="draft.requestExample"
              spellcheck="false"
              placeholder="Тело для просмотра в карточке метода"
            />
          </label>
          <small
            >Пример не ограничивает запросы. Проверки заголовков, пути и
            содержимого доступны в правилах.</small
          >
          <button class="primary" @click="editor = 1">К ответу →</button>
        </div>
        <div v-show="editor === 1">
          <ResponseOptions
            :reply="draft.default"
            :method="builtin(draft) ? draft.method : undefined"
            :profileHappy="builtin(draft) && selectedService.happyPath"
            wide
            :request="draft.requestExample"
            :success="draft.success"
            :modes="modes(draft)"
            :labels="labels"
          >
            <Fixtures v-if="builtin(draft)" :cmd="draft" :logs="logs" />
          </ResponseOptions>
          <label v-if="draft.method === 'getSession'"
            >Срок сессии, с<input type="number" v-model="draft.default.ttl"
          /></label>
          <label
            >Задержка, мс (для таймаута 0 означает 60 с)<input
              type="number"
              v-model="draft.default.delay"
          /></label>
          <small v-if="draft.default.mode === 'template'" v-pre
            >{"id":"{{ path.id }}","name":"{{ body.name }}"}</small
          >
        </div>
        <div v-show="editor === 2">
          <Rules :cmd="draft" :modes="modes(draft)" :labels="labels" />
        </div>
        <footer>
          <button class="primary" @click="saveCommand">Сохранить</button>
          <button
            v-if="!adding"
            :disabled="
              original !==
              [draft.port, draft.verb, draft.path, draft.method].join(' ')
            "
            @click="post('commands/next', draft)"
          >
            Только один раз
          </button>
          <button v-if="!adding" class="danger" @click="remove">Удалить</button>
        </footer>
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
          >Порт HTTP<input
            :disabled="!adding"
            type="number"
            v-model="service.port"
        /></label>
        <label
          >Порт HTTPS
          <input
            type="number"
            :placeholder="
              String(
                service.port <= 64535
                  ? service.port + 1000
                  : service.port - 1000,
              )
            "
            :value="service.httpsPort"
            @input="
              service.httpsPort =
                $event.target.value === '' ? null : Number($event.target.value)
            "
          />
        </label>
        <label v-if="!imported"
          >DNS-имя для сети
          <input v-model.trim="service.hostName" :placeholder="machine" />
        </label>
        <small
          >Без схемы и порта. Пустое поле использует имя машины. Изменения
          применятся при сохранении.</small
        >
        <label v-if="service.provider === 'trivio'"
          ><input type="checkbox" v-model="service.happyPath" /> Использовать
          примеры Trivio вместо ответов по данным профиля</label
        >
        <label v-if="service.provider === 'trivio' && !imported"
          >route_host (пусто — автоматически)<input v-model="service.routeHost"
        /></label>
        <label
          ><input type="checkbox" v-model="service.enabled" /> Запускать</label
        >
        <label
          ><input
            type="checkbox"
            :disabled="!!imported"
            v-model="service.lan"
          />
          Открыть в локальной сети</label
        >
        <p>
          LAN открывает оба порта. Используйте тестовую сеть и вымышленные
          данные.
          <a href="/api/certificate" download>Скачать действующий сертификат</a>
          <small style="overflow-wrap: anywhere"
            >SHA-256 · {{ fingerprint }}</small
          >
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
