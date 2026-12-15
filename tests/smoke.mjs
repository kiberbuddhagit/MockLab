import { network } from "./network.mjs";
import { transport, machine } from "./transport.mjs";
import { testImport } from "./openapi.mjs";
import { responses as testResponses } from "./responses.mjs";
import { contracts } from "./contracts.mjs";
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { setTimeout as wait } from "node:timers/promises";

const exe = resolve(
  process.argv[2] ??
    (process.platform === "win32"
      ? "artifacts/win-x64/MockLab.exe"
      : "artifacts/linux-x64/MockLab"),
);
const cwd = mkdtempSync(join(tmpdir(), "mocklab-"));
const root = "http://127.0.0.1:8500/";
const rpc = "http://127.0.0.1:8501/api/clientapi/json";
const ping = "http://127.0.0.1:8502/ping";
let child;
async function start() {
  child = spawn(exe, ["--no-browser"], {
    cwd,
    env: { ...process.env, MOCKLAB_DATA: cwd, MOCKLAB_HOST: machine },
    stdio: ["ignore", "pipe", "inherit"],
  });
  await new Promise((ok, fail) => {
    const timer = setTimeout(() => fail(Error("Startup timeout")), 15000);
    child.on("error", fail);
    child.on("exit", () => {
      clearTimeout(timer);
      fail(Error("Unexpected exit"));
    });
    child.stdout.on("data", (buf) => {
      if (buf.toString().includes(root)) {
        clearTimeout(timer);
        ok();
      }
    });
  });
}
async function stop() {
  if (child?.pid && child.exitCode === null && !child.signalCode) {
    const done = once(child, "exit");
    child.kill();
    await done;
  }
}
function post(url, data) {
  return fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-MockLab": "1" },
    body: JSON.stringify(data),
  });
}
async function call(method, params) {
  const res = await post(rpc, { id: 7, method, params });
  const body = await res.json();
  assert.equal(body.id, 7);
  return body.result;
}
const login = async () =>
  (await call("getSession", { login: "qa", password: "fake" })).session
    .session_id;
const countries = (sessionId) => call("getCountryList", { sessionId });
const snapshot = async () =>
  (await (await fetch(root + "api/state")).json()).state;
try {
  await start();
  const html = await (await fetch(root)).text();
  assert.match(html, /MockLab/);
  for (const [, url] of html.matchAll(/(?:src|href)="([^"]+)"/g))
    assert.equal((await fetch(new URL(url, root))).status, 200);
  assert.equal((await fetch("http://127.0.0.1:8502/api/state")).status, 404);
  assert.equal((await fetch(ping)).status, 200);
  const cmds = (await snapshot()).commands;
  async function set(name, mode, extra = {}, action = "next") {
    const cmd = cmds.find((c) => c.method === name);
    assert.equal(
      (
        await post(root + "api/commands/" + action, {
          ...cmd,
          default: { ...cmd.default, mode, ...extra },
        })
      ).status,
      200,
    );
  }
  const token = await login();
  assert.equal(token.length, 32);
  assert.equal((await countries(token)).countries[0].country_code, "RU");
  assert.deepEqual(
    (await call("groupsList", { sessionId: token, companyId: [1] })).groups,
    [],
  );
  await set("getCountryList", "invalid");
  assert.equal((await countries(token)).result, false);
  assert.equal((await countries(token)).result, false);
  await set("getSession", "invalid");
  assert.equal((await countries(await login())).result, false);
  await set("getSession", "once");
  const single = await login();
  assert.equal((await countries(single)).result, true);
  assert.equal((await countries(single)).result, false);
  await set("getSession", "normal", { ttl: 1 });
  const expired = await login();
  await wait(1100);
  assert.equal((await countries(expired)).result, false);
  await set("", "static", { status: 503, delay: 150 });
  const t = Date.now();
  const responses = await Promise.all(
    Array.from({ length: 8 }, () => fetch(ping)),
  );
  assert.equal(responses.filter((r) => r.status === 503).length, 1);
  assert.ok(Date.now() - t >= 140);
  await set("", "abort");
  await assert.rejects(
    fetch(ping, { method: "GET", headers: { connection: "close" } }),
  );
  // Nested secrets are only accessible via an explicit local POST.
  const read = async (path) => (await fetch(root + "api/" + path)).json();
  const send = async (path, data) => {
    const res = await post(root + "api/" + path, data);
    assert.equal(res.status, 200, path);
    return res;
  };
  // Response bytes may arrive before the server publishes the completed exchange.
  const recorded = async (predicate) => {
    for (let i = 0; i < 100; i++) {
      const entry = (await snapshot()).history.find(predicate);
      if (entry) return entry;
      await wait(20);
    }
    assert.fail("Journal entry not recorded");
  };
  const existing = new Set((await snapshot()).history.map((e) => e.id));
  const secret = JSON.stringify({
    id: "job-5",
    method: "getSession",
    params: { login: "rx", password: "fake-secret" },
  });
  const auth = await fetch(rpc + "?token=hidden-value", {
    method: "POST",
    headers: { Authorization: "Bearer fake-secret", "X-Test": "qa" },
    body: secret,
  });
  const authText = await auth.text();
  const sid = JSON.parse(authText).result.session.session_id;
  const key = (
    await recorded(
      (e) =>
        e.command === "getSession" && !existing.has(e.id) && e.outcome === "OK",
    )
  ).id;
  const safe = await read("log/" + key);
  for (const s of ["fake-secret", sid, "hidden-value"])
    assert.ok(!JSON.stringify(safe).includes(s));
  assert.equal(
    (await fetch(root + "api/log/" + key + "/raw", { method: "POST" })).status,
    403,
  );
  const original = await (await send("log/" + key + "/raw")).json();
  assert.equal(original.requestBody, secret);
  assert.equal(original.responseBody, authText);
  assert.equal(original.responseHeaders["Content-Type"][0], "application/json");
  assert.equal(original.requestHeaders.Authorization[0], "Bearer fake-secret");
  assert.ok(original.trace.some((t) => t.includes("getSession")));
  const repeat = await (await send("log/" + key + "/repeat")).json();
  assert.equal((await read("log/" + repeat.id)).replay, true);
  const user = (
    await call("setUser", {
      sessionId: sid,
      user: { user_id: 0, user_first_name: "Иван" },
    })
  ).user;
  assert.ok(user.user_id > 0);
  assert.deepEqual(
    (await call("getUser", { sessionId: sid, userId: user.user_id })).user,
    user,
  );
  await send("data/8501", { countries: [{ country_code: "QA" }] });
  assert.equal((await countries(sid)).countries[0].country_code, "QA");
  const profile = await read("profile/8501");
  profile.service.port = 8599;
  await send("profile", profile);
  assert.equal((await post(root + "api/profile", profile)).status, 400);
  const base = cmds.find((c) => c.method === "");
  const response = {
    ...base.default,
    mode: "template",
    body: JSON.stringify({
      list: "{{data.items}}",
      id: "{{body.id}}",
      echo: "{{query.name}}",
      header: "{{header.X-Test}}",
      nested: { ok: true },
    }),
  };
  const condition = (source, field, equalsValue) => ({
    source,
    field,
    equalsValue,
  });
  const rules = [
    {
      name: "xml",
      when: [condition("xml", "action", "Sort")],
      response: { ...response, body: '{"value":"{{xml.action}}"}' },
    },
    {
      name: "rx",
      when: [
        condition("header", "X-Test", "ok"),
        condition("query", "n", "3"),
        condition("body", "id", "7"),
      ],
      response,
    },
  ];
  await send("data/8502", { items: [1, false, "abc"] });
  await send("commands/add", {
    ...base,
    verb: "POST",
    path: "/dynamic",
    rules,
  });
  const url = ping.replace("ping", "dynamic?n=3&name=test");
  assert.deepEqual(
    await (
      await fetch(url, {
        method: "POST",
        headers: { "X-Test": "ok" },
        body: '{"id":7}',
      })
    ).json(),
    {
      list: [1, false, "abc"],
      id: 7,
      echo: "test",
      header: "ok",
      nested: { ok: true },
    },
  );
  await recorded((e) => e.reason.includes("rx"));
  assert.deepEqual(
    await (
      await fetch(url, {
        method: "POST",
        body: "<root><action>Sort</action></root>",
      })
    ).json(),
    { value: "Sort" },
  );
  assert.deepEqual(await (await post(url, { id: 8 })).json(), { ok: true });
  await contracts({ call, sid, send, post, snapshot, rpc, ping });
  await testResponses({
    post,
    send,
    read,
    root,
    rpc,
    snapshot,
    recorded,
    call,
  });
  await testImport({ send, post, root, read, snapshot, recorded });
  await network({ read, post, send, root, rpc, call, set, snapshot });
  await transport({root, set, recorded, call});
  await send("log/clear");
  assert.equal((await snapshot()).history.length, 0);
  const fingerprint = (await read("state")).fingerprint;
  await set("", "static", { status: "", body: "mock" }, "save");
  await stop();
  await start();
  assert.equal((await read("state")).fingerprint, fingerprint);
  const saved = (await snapshot()).commands.find(c => c.port === 8502 && c.path === "/ping");
  assert.equal(saved.default.status, "");
  assert.equal(saved.default.body, "mock");
  await send("commands/save", {...saved, default:{...saved.default, status:409}});
  assert.equal(await (await fetch(ping)).text(), "mock");
  const clone = rpc.replace("8501", "8599");
  const invoke = async (method, params) =>
    (await (await post(clone, { method, params })).json()).result;
  const isolated = (
    await invoke("getSession", { login: "qa", password: "test" })
  ).session.session_id;
  assert.equal((await countries(isolated)).result, false);
  assert.equal(
    (await invoke("getCountryList", { sessionId: isolated })).countries[0]
      .country_code,
    "QA",
  );
  console.log("MockLab smoke passed");
} finally {
  await stop();
  rmSync(cwd, { recursive: true, force: true });
}
