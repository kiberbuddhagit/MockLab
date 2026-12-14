import assert from "node:assert/strict";
import { routes, mask } from "../web/openapi.mjs";

export async function testImport({
  send,
  post,
  root,
  read,
  snapshot,
  recorded,
}) {
  const spec = `openapi: 3.1.0
servers:
  - url: https://demo:password@site.test/v2
paths:
  /stores/{id}:
    get:
      summary: Read store
      responses:
        '200':
          headers:
            X-Test:
              schema: {type: string, example: mock}
          content:
            application/json:
              schema: {$ref: '#/components/schemas/Store'}
  /stores/latest:
    get:
      responses:
        '200':
          content:
            application/json:
              example: {latest: true}
components:
  schemas:
    Store:
      type: object
      properties:
        id: {type: integer, example: 47}
        active: {type: boolean}
`;
  const commands = routes(spec, 8502);
  assert.equal(commands.length, 2);
  assert.equal(JSON.stringify(commands).includes("password"), false);
  assert.equal(commands[0].path, "/v2/stores/{id}");
  assert.throws(() =>
    routes(
      spec.replace("#/components", "https://external.test/components"),
      8502,
    ),
  );
  assert.equal(
    routes(
      JSON.stringify({
        swagger: "2.0",
        paths: {
          "/ping": {
            get: {
              responses: { 200: { schema: { type: "string", example: "ok" } } },
            },
          },
        },
      }),
      8502,
    )[0].default.body,
    '"ok"',
  );
  assert.equal(mask("https://x:y@site.test"), "https://•••@site.test");
  await send("import", commands);
  const base = "http://127.0.0.1:8502/v2/stores/";
  const r = await fetch(base + "5");
  assert.equal(r.headers.get("X-Test"), "mock");
  assert.deepEqual(await r.json(), { id: 47, active: true });
  assert.deepEqual(await (await fetch(base + "latest")).json(), {
    latest: true,
  });
  const extra = { ...commands[0], path: "/not-added" };
  assert.equal(
    (await post(root + "api/import", [extra, commands[0]])).status,
    400,
  );
  assert.equal((await fetch("http://127.0.0.1:8502/not-added")).status, 404);
  const old = (await snapshot()).commands.find((c) => c.title === "Read store");
  await send("replace", {
    original: old.key,
    command: {
      ...old,
      verb: "PATCH",
      default: {
        ...old.default,
        mode: "template",
        body: '{"id":"{{path.id}}"}',
      },
    },
  });
  assert.equal((await fetch(base + "5")).status, 404);
  assert.deepEqual(
    await (await fetch(base + "5", { method: "PATCH" })).json(),
    { id: "5" },
  );
  const addr = "https://demo:password@site.test/r";
  await send("commands/add", {
    ...extra,
    path: "/credential-test",
    default: {
      ...extra.default,
      status: 302,
      headers: [{ name: "Location", value: addr }],
      body: JSON.stringify({ url: addr }),
    },
  });
  const redirect = await fetch("http://127.0.0.1:8502/credential-test", {
    redirect: "manual",
  });
  assert.equal(redirect.headers.get("location"), addr);
  const entry = await recorded((e) => e.command.includes("/credential-test"));
  assert.ok(
    !JSON.stringify(await read("log/" + entry.id)).includes("password"),
  );
  const raw = await (await send("log/" + entry.id + "/raw")).json();
  assert.equal(raw.responseHeaders.Location[0], addr);
  console.log("OpenAPI imports, routing, editing and URL masks passed");
}
