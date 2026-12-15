import assert from "node:assert/strict";
import net from "node:net";
import { once } from "node:events";
import { example, providerExample } from "../web/response.mjs";
import { machine } from "./transport.mjs";

export async function network({
  read,
  post,
  send,
  root,
  rpc,
  call,
  set,
  snapshot,
}) {
  assert.equal(JSON.parse(example(503)).error, "Service Unavailable");
  assert.match(example(502, true), /502 Bad Gateway/);
  assert.equal(example(204, true), "");
  assert.equal(
    JSON.parse(providerExample("invalid", "getUser", "")).result.error_code,
    "INVALID_SESSION",
  );
  const local = (await read("state")).active.find((x) => x.port === 8501);
  const check = () =>
    post(root + "api/network/8501?tls=true").then((r) => r.json());
  assert.equal((await check()).ok, true);
  const count = (await snapshot()).history.length;
  await check();
  assert.equal((await snapshot()).history.length, count);
  const login = async () =>
    (
      await post(rpc, {
        method: "getSession",
        params: { login: "qa", password: "demo" },
      })
    ).json();
  await set("getSession", "normal", {
    overrideBody: '{"id":"{{body.id}}","result":{"result":true}}',
  });
  const before = (await snapshot()).sessions.length;
  assert.equal((await login()).result.session, undefined);
  assert.equal((await snapshot()).sessions.length, before);
  const token = (await login()).result.session.session_id;
  await send("services", { ...local, lan: true });
  assert.equal((await login()).result.route_host, machine + ":8501");
  assert.equal(
    (await call("getCountryList", { sessionId: token })).result,
    true,
  );

  const blocker = net.createServer().listen(0, "127.0.0.1");
  await once(blocker, "listening");
  const httpsPort = blocker.address().port;
  try {
    assert.equal(
      (await post(root + "api/services", { ...local, httpsPort })).status,
      409,
    );
    assert.equal((await login()).result.route_host, machine + ":8501");
  } finally {
    blocker.close();
    await once(blocker, "close");
  }
  await send("services", { ...local, httpsPort });
  assert.equal((await check()).ok, true);
  await send("services", local);
  assert.equal((await login()).result.route_host, "127.0.0.1:8501");
  const html = "<!doctype html><title>502 Bad Gateway</title>";
  const user = {
    user_id: 0,
    user_first_name: "После ошибки",
    user_tab_num: "net-test",
    user_last_name: "Тест",
    user_email: "test@mocklab.test",
  };
  await send("data/8501", { strictUsers: false });
  await set("setUser", "normal", {
    status: 502,
    type: "text/html; charset=utf-8",
    overrideBody: html,
  });
  const response = await post(rpc, {
    method: "setUser",
    params: { sessionId: token, user },
  });
  assert.equal(response.status, 502);
  assert.match(response.headers.get("content-type"), /^text\/html/);
  assert.equal(await response.text(), html);
  assert.ok(
    (
      await call("getUsersByTabNum", { sessionId: token, tabNum: "net-test" })
    ).users.some((u) => u.user_tab_num === "net-test"),
  );
  await set("getSession", "static", {
    type: "text/html",
    status: 503,
    body: html,
  });
  const sessions = (await snapshot()).sessions.length;
  assert.equal(await (await post(rpc, { method: "getSession" })).text(), html);
  assert.equal((await snapshot()).sessions.length, sessions);
  console.log(
    "LAN, hot rebind, rollback, diagnostics and HTML after write passed",
  );
}
