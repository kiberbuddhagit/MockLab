<script setup>
import { ref } from "vue";
import { ChevronRight, Braces, FileCode2, Layers3 } from "lucide-vue-next";
defineProps(["methods", "commands"]);
defineEmits(["custom", "trivio", "openapi"]);
const catalog = ref(false),
  q = ref("");
</script>
<template>
  <h2>{{ catalog ? "Методы Trivio" : "Добавить метод" }}</h2>
  <template v-if="!catalog">
    <button class="choice" @click="$emit('custom')">
      <Braces />
      <div>Свой метод<small>Задайте путь, глагол и ответ</small></div>
      <ChevronRight />
    </button>
    <button class="choice" @click="catalog = true">
      <Layers3 />
      <div>Из Trivio<small>35 готовых контрактов с примерами</small></div>
      <ChevronRight />
    </button>
    <button class="choice" @click="$emit('openapi')">
      <FileCode2 />
      <div>
        Из OpenAPI<small>Выберите операции из файла или по ссылке</small>
      </div>
      <ChevronRight />
    </button>
  </template>
  <template v-else>
    <div class="inline">
      <button @click="catalog = false">Назад</button
      ><input placeholder="Найти метод Trivio" v-model="q" />
    </div>
    <button
      class="choice"
      v-for="m in methods.filter((x) =>
        x.toLowerCase().includes(q.toLowerCase()),
      )"
      @click="$emit('trivio', m)"
    >
      <div>
        {{ m
        }}<small v-if="commands.some((c) => c.method === m)"
          >Уже есть · создать на другом пути</small
        >
      </div>
      <ChevronRight />
    </button>
  </template>
</template>
