import { parse } from "yaml";
export const verbs = [
  "GET",
  "POST",
  "PUT",
  "PATCH",
  "DELETE",
  "HEAD",
  "OPTIONS",
  "TRACE",
];
export const pretty = (v) => JSON.stringify(v, null, 2);
export const mask = (s) => s.replace(/(https?:\/\/)[^\s/?#]*@/gi, "$1•••@");
export function routes(text, port, random = false) {
  if (text.length > 5000000) throw Error("Размер документа превышает 5 МБ");
  let spec;
  try {
    spec = JSON.parse(text);
  } catch {
    try {
      spec = parse(text, { maxAliasCount: 40 });
    } catch {
      throw Error("Проверьте синтаксис JSON или YAML");
    }
  }
  if (
    !spec?.paths ||
    !(String(spec.openapi).startsWith("3.") || String(spec.swagger) === "2.0")
  )
    throw Error("Нужен OpenAPI 3.x или Swagger 2.0 с разделом paths.");
  function resolve(o) {
    const seen = new Set();
    while (o?.$ref) {
      const ref = o.$ref;
      if (typeof ref !== "string" || !ref.startsWith("#/"))
        throw Error("Внешняя ссылка $ref. Объедините описание в один файл.");
      if (seen.has(ref)) return {};
      seen.add(ref);
      o = ref
        .slice(2)
        .split("/")
        .reduce((v, k) => {
          k = decodeURIComponent(k).replace(/~1/g, "/").replace(/~0/g, "~");
          if (!v || !Object.hasOwn(v, k))
            throw Error("Не найдена внутренняя ссылка $ref");
          return v[k];
        }, spec);
    }
    return o || {};
  }
  let count = 0;
  function sample(raw, depth = 0) {
    if (depth > 10) return null;
    if (++count > 30000) throw Error("Слишком сложная схема");
    const s = resolve(raw);
    if (!random) {
      if (Object.hasOwn(s, "example")) return s.example;
      if (s.examples?.length) return s.examples[0];
      if (Object.hasOwn(s, "default")) return s.default;
    }
    if (s.const !== undefined) return s.const;
    if (s.enum?.length)
      return s.enum[random ? Math.floor(Math.random() * s.enum.length) : 0];
    if (s.oneOf || s.anyOf) return sample((s.oneOf || s.anyOf)[0], depth + 1);
    if (s.allOf || s.properties || s.type === "object") {
      const result = Object.create(null);
      for (const t of s.allOf || [])
        Object.assign(result, sample(t, depth + 1));
      for (const [k, v] of Object.entries(s.properties || {}))
        result[k] = sample(v, depth + 1);
      return result;
    }
    if (s.items || s.type === "array") return [sample(s.items, depth + 1)];
    const n = random ? Math.floor(Math.random() * 9000) + 1000 : 1;
    if (s.type === "boolean") return random ? Math.random() > 0.5 : true;
    if (["integer", "number"].includes(s.type))
      return Math.min(
        s.maximum ?? Infinity,
        Math.max(s.minimum ?? -Infinity, n),
      );
    const formats = {
      email: "qa" + n + "@example.test",
      uuid: crypto.randomUUID(),
      date: "2026-12-14",
      "date-time": "2026-12-14T12:00:00Z",
      uri: "https://example.test/" + n,
    };
    return formats[s.format] || "sample-" + n;
  }
  function value(media) {
    const first = Object.values(media?.examples || {})[0];
    if (!random || !media?.schema) {
      if (media?.example !== undefined) return media.example;
      if (first !== undefined) return resolve(first).value ?? first;
    }
    return media?.schema ? sample(media.schema) : undefined;
  }
  const list = [];
  const prefix = spec.basePath || spec.servers?.[0]?.url || "/";
  const base = new URL(
    prefix.replace(
      /\{([^}]+)\}/g,
      (_, key) => spec.servers?.[0]?.variables?.[key]?.default || "api",
    ),
    "https://example.test",
  ).pathname.replace(/\/$/, "");
  for (const [path, item] of Object.entries(spec.paths)) {
    for (const [key, op] of Object.entries(resolve(item))) {
      const verb = key.toUpperCase();
      if (!verbs.includes(verb) || !path.startsWith("/")) continue;
      const codes = Object.keys(op.responses || {});
      const code =
        codes.find((x) => /^2\d\d$/.test(x)) ||
        codes.find((x) => /^[2-5]\d\d$/.test(x)) ||
        "default";
      const response = resolve(op.responses?.[code]);
      const status = code === "default" ? 200 : Number(code);
      const type =
        Object.keys(response.content || {}).find((k) => k.includes("json")) ||
        Object.keys(response.content || {})[0] ||
        op.produces?.[0] ||
        spec.produces?.[0] ||
        "application/json";
      const raw = response.content
        ? value(response.content[type])
        : (!random || !response.schema) &&
            response.examples?.[type] !== undefined
          ? response.examples[type]
          : value(response);
      const serialize = (v, mime) =>
        v === undefined
          ? ""
          : typeof v === "string" && !mime.includes("json")
            ? v
            : pretty(v);
      const headers = [];
      for (const [name, field] of Object.entries(response.headers || {})) {
        if (
          /^(content-length|transfer-encoding|content-type|connection|keep-alive|upgrade|trailer)$/i.test(
            name,
          )
        )
          continue;
        const h = resolve(field),
          v = value(h) ?? sample(h);
        if (/^[\x20-\x7e]*$/.test(String(v)))
          headers.push({ name, value: String(v) });
      }
      const req = resolve(op.requestBody).content || {};
      const mime = Object.keys(req)[0] || "application/json";
      const body = value(
        req[mime] || op.parameters?.find((p) => p.in === "body"),
      );
      list.push({
        verb,
        path: base + path,
        port,
        method: "",
        title: op.summary || op.operationId || path,
        requestExample: serialize(body, mime),
        default: {
          mode: "static",
          status,
          type,
          headers,
          body: status === 204 || verb === "HEAD" ? "" : serialize(raw, type),
          ttl: 1800,
          delay: 0,
        },
      });
    }
  }
  if (!list.length || list.length > 2000)
    throw Error("Выберите описание с 1–2000 операциями.");
  return list;
}
