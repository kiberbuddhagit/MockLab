<script setup lang="ts">
import ResponseOptions from "./ResponseOptions.vue";
const props = defineProps<{ cmd: any; modes: string[]; labels: any }>();
const condition = () => ({ source: "query", field: "test", equalsValue: "1" });
function add() {
  const rules = (props.cmd.rules ??= []);
  rules.push({
    name: "Правило " + (rules.length + 1),
    when: [condition()],
    response: {
      ...JSON.parse(JSON.stringify(props.cmd.default)),
      mode: "static",
      status: 503,
      body: '{"error":"test"}',
    },
  });
}
</script>
<template>
  <h3>Условия ответа</h3>
  <p>
    После разового ответа проверяются правила сверху вниз. Первое полное
    совпадение заменяет постоянный ответ.
  </p>
  <fieldset v-for="(r, i) in cmd.rules" :key="i">
    <legend>№ {{ i + 1 }}</legend>
    <input v-model="r.name" placeholder="Название" />
    <button
      :disabled="i === 0"
      @click="cmd.rules.splice(i - 1, 0, ...cmd.rules.splice(i, 1))"
    >
      ↑
    </button>
    <button @click="cmd.rules.splice(i, 1)">Удалить</button>
    <div v-for="(w, k) in r.when">
      <select v-model="w.source">
        <option v-for="s in ['path', 'query', 'header', 'body', 'xml', 'data']">
          {{ s }}
        </option>
      </select>
      <input v-model="w.field" placeholder="Поле" />
      <input v-model="w.equalsValue" placeholder="Равно" />
      <button v-if="r.when.length > 1" @click="r.when.splice(k, 1)">×</button>
    </div>
    <button @click="r.when.push(condition())">＋ И</button>
    <select v-model="r.response.mode">
      <option v-for="m in modes" :value="m">{{ labels[m] }}</option>
    </select>
    <ResponseOptions
      :reply="r.response"
      :method="modes.includes('happy') ? cmd.method : undefined"
    />
    <template v-if="['static', 'template'].includes(r.response.mode)">
      <label>HTTP<input type="number" v-model="r.response.status" /></label>
      <label>Content-Type<input v-model="r.response.type" /></label>
      <label>Тело<textarea v-model="r.response.body" rows="5" /></label
    ></template>
    <label
      >Задержка, мс<input type="number" v-model="r.response.delay"
    /></label>
  </fieldset>
  <button @click="add">＋ Правило</button>
</template>
<style scoped>
fieldset {
  border: 1px solid #cdd9e4;
  border-radius: 10px;
  margin-bottom: 12px;
  padding: 12px;
  min-width: 0;
}
fieldset div {
  display: flex;
  gap: 4px;
  margin: 10px 0;
}
fieldset div input {
  width: 32%;
  min-width: 0;
}
</style>
