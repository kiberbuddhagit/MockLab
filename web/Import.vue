<script setup>
import { ref, computed } from "vue";
import { routes, mask } from "./openapi.mjs";
import { FileUp, Link, ArrowRight } from "lucide-vue-next";
const props = defineProps(["port", "commands"]);
const emit = defineEmits(["done"]);
const text = ref(""),
  url = ref(""),
  random = ref(false),
  rows = ref([]),
  busy = ref(false),
  error = ref("");
const key = (c) =>
  c.verb + " " + c.path.replace(/\{[^{}]+\}/g, "{}").toLowerCase();
const chosen = computed(() => rows.value.filter((r) => r.selected));
function parse() {
  try {
    const existing = new Set(props.commands.filter((c) => !c.method).map(key));
    rows.value = routes(text.value, props.port, random.value).map((c) => {
      const blocked = existing.has(key(c));
      existing.add(key(c));
      return { c, blocked, selected: !blocked };
    });
    error.value = "";
  } catch (e) {
    error.value =
      e instanceof TypeError
        ? "Неверная структура описания API"
        : mask(e.message);
  }
}
async function load() {
  busy.value = true;
  try {
    const u = new URL(url.value);
    if (!["http:", "https:"].includes(u.protocol)) throw Error();
    u.username = u.password = "";
    url.value = u.href;
    const r = await fetch(u, {
      credentials: "omit",
      referrerPolicy: "no-referrer",
      signal: AbortSignal.timeout(15000),
    });
    if (!r.ok) throw Error();
    text.value = await r.text();
    parse();
  } catch {
    error.value =
      "Не удалось загрузить описание. Проверьте адрес и CORS или выберите локальный файл.";
  } finally {
    busy.value = false;
  }
}
async function save() {
  busy.value = true;
  try {
    const r = await fetch("/api/import", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-MockLab": "1" },
      body: JSON.stringify(chosen.value.map((r) => r.c)),
    });
    if (!r.ok) throw Error();
    emit("done", chosen.value.length);
  } catch {
    error.value = "Проверьте конфликты путей и заголовки. Ничего не добавлено.";
  } finally {
    busy.value = false;
  }
}
async function file(e) {
  const f = e.target.files[0];
  if (f) {
    text.value = await f.text();
    parse();
  }
  e.target.value = "";
}
</script>
<template>
  <h2>Импорт OpenAPI</h2>
  <template v-if="!rows.length">
    <p>OpenAPI 3.x или Swagger 2.0 · JSON и YAML</p>
    <label
      ><input type="checkbox" v-model="random" /> Сгенерировать значения по
      схеме вместо примеров</label
    >
    <label class="upload"
      ><FileUp /> Выбрать описание API<input
        hidden
        type="file"
        accept=".json,.yaml,.yml"
        @change="file"
    /></label>
    <div class="inline">
      <input
        type="url"
        v-model="url"
        placeholder="https://example.test/openapi.json"
      /><button :disabled="!url || busy" @click="load">
        <Link /> Загрузить
      </button>
    </div>
    <small
      >Адрес загружает браузер без логина, пароля и cookie. Сервис должен
      разрешать CORS.</small
    >
    <label
      >Или вставьте описание<textarea
        v-model="text"
        rows="7"
        placeholder="openapi: 3.1.0"
      />
    </label>
    <button class="primary" :disabled="!text || busy" @click="parse">
      Выбрать операции <ArrowRight />
    </button>
  </template>
  <template v-else>
    <p>
      Выбрано {{ chosen.length }} из {{ rows.length }} · порт {{ port }}.
      Совпадающие маршруты пропускаются.
    </p>
    <button @click="rows = []">Назад</button>
    <button @click="rows.forEach((r) => (r.selected = !r.blocked))">Все</button
    ><button @click="rows.forEach((r) => (r.selected = false))">
      Снять выбор
    </button>
    <label class="op" v-for="r in rows"
      ><input type="checkbox" :disabled="r.blocked" v-model="r.selected" />
      <b>{{ r.c.verb }}</b> {{ r.c.path }} ·
      {{ r.blocked ? "Уже есть" : r.c.default.status
      }}<small>{{ r.c.title }}</small></label
    >
    <footer>
      <button class="primary" :disabled="!chosen.length || busy" @click="save">
        Импортировать · {{ chosen.length }}
      </button>
    </footer>
  </template>
  <p class="bad">{{ error }}</p>
</template>
<style scoped>
.upload {
  cursor: pointer;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 12px;
  padding: 36px;
  border: 1px dashed #8195bd;
  border-radius: 12px;
  color: #425cb2;
  background: #f4f7ff;
}
.op {
  border-bottom: 1px solid #e8ebf3;
  margin: 0;
  padding: 14px 0;
}
.op small {
  margin-left: 24px;
}
</style>
