<script setup>
import { ref, computed } from "vue";
import { Shuffle, BookOpen } from "lucide-vue-next";
import { pretty } from "./openapi.mjs";
const props = defineProps(["cmd", "logs"]);
const trouble = ref("");
const recorded = computed(() =>
  props.logs.filter(
    (e) =>
      e.command === props.cmd.method && e.status === 200 && e.outcome === "OK",
  ),
);
async function apply(source) {
  const c = props.cmd;
  try {
    trouble.value = "";
    const demo = await (await fetch("/api/trivio/examples/" + c.method)).json();
    const original = JSON.stringify(demo);
    let body = demo;
    if (source === "random") {
      const n = Math.floor(Math.random() * 80000) + 1000;
      function fill(obj) {
        for (const k of Object.keys(obj)) {
          const v = obj[k];
          if (v && typeof v === "object") fill(v);
          else if (typeof v === "number" && /_id$|^orderId$/.test(k) && v > 0)
            obj[k] = n + v;
          else if (k === "user_first_name")
            obj[k] = ["Елена", "Ольга", "Вера", "Анна"][n % 4];
          else if (k === "user_email") obj[k] = "qa" + n + "@example.test";
          else if (
            typeof v === "string" &&
            /name$|_login$|_tab_num$|_no$/.test(k) &&
            v
          )
            obj[k] = v + " " + n;
        }
      }
      fill(body.result);
      if (JSON.stringify(body) === original)
        body.result.currency_code = ["USD", "EUR", "KZT"][n % 3];
    } else if (source !== "sample") {
      if (
        !confirm(
          "Сохранить ответ из истории как пример? Проверьте тестовые данные перед сохранением.",
        )
      )
        return;
      const response = await fetch("/api/log/" + source + "/raw", {
        method: "POST",
        headers: { "X-MockLab": "1" },
      });
      const log = await response.json();
      if (log.entry.port !== c.port || log.entry.command !== c.method)
        throw Error();
      body = JSON.parse(log.responseBody);
      if (body.result?.result !== true) throw Error();
      if ("id" in body) body.id = demo.id;
      if (c.method === "getSession") {
        if ("route_host" in body.result) body.result.route_host = demo.result.route_host;
        const session = body.result.session;
        if (session && typeof session === "object")
          for (const key of ["session_id", "session_expire"])
            if (key in session) session[key] = demo.result.session[key];
      }
    }
    c.default.mode = "happy";
    c.default.status = 200;
    c.default.happyBody = source === "sample" ? null : pretty(body);
  } catch {
    trouble.value = "Не удалось прочитать успешный ответ.";
  }
}
</script>
<template>
  <h4>Заполнить ответ Trivio</h4>
  <section>
    <button @click="apply('sample')"><BookOpen />Из контракта</button
    ><button @click="apply('random')"><Shuffle />Случайные данные</button>
    <select
      aria-label="Из истории"
      :disabled="!recorded.length"
      @change="
        apply($event.target.value);
        $event.target.value = '';
      "
    >
      <option value="">Из истории · {{ recorded.length }}</option>
      <option v-for="e in recorded" :value="e.id">
        #{{ e.id }} · {{ new Date(e.time).toLocaleString() }}
      </option>
    </select>
  </section>
  <p v-if="trouble" class="bad">{{ trouble }}</p>
</template>
