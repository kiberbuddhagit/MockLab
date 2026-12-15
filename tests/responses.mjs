import assert from "node:assert/strict";

export async function responses({
  post,
  send,
  read,
  root,
  rpc,
  snapshot,
  recorded,
  call,
}) {
  const before = await snapshot();
  const cmd = before.commands.find(
    (c) => c.port === 8501 && c.method === "getSession",
  );
  const config = before.services.find((s) => s.port === cmd.port);
  const headers = [
    { name: "Retry-After", value: "-1" },
    { name: "Set-Cookie", value: "a=fake" },
    { name: "Set-Cookie", value: "b=fake" },
  ];
  const failure = { ...cmd.default, mode: "static", status: 503, headers };
  const login = () =>
    post(rpc, {
      id: "rx",
      method: "getSession",
      params: { login: "qa", password: "test" },
    });
  for (const [name, value] of [
    ["Bad Name", "ok"],
    ["Retry-After", "1\r\nX: bad"],
    ["Content-Length", "1"],
    ["Transfer-Encoding", "chunked"],
  ]) {
    const res = await post(root + "api/commands/next", {
      ...cmd,
      default: { ...failure, headers: [{ name, value }] },
    });
    assert.equal(res.status, 400, name);
  }
  await send("commands/next", { ...cmd, default: failure });
  const failed = await login();
  assert.equal(failed.status, 503);
  assert.equal(failed.headers.get("retry-after"), "-1");
  assert.deepEqual(failed.headers.getSetCookie(), ["a=fake", "b=fake"]);
  await failed.text();
  const entry = await recorded(
    (e) => e.command === "getSession" && e.status === 503,
  );
  const safe = await read("log/" + entry.id);
  assert.deepEqual(safe.responseHeaders["Retry-After"], ["-1"]);
  assert.ok(!JSON.stringify(safe).includes("a=fake"));
  const ok = await login();
  assert.equal(ok.status, 200);
  assert.equal(ok.headers.get("Retry-After"), null);
  assert.ok((await ok.json()).result.session.session_id);

  await send("services", { ...config, happyPath: true });
  const sample = await read("trivio/examples/getSession");
  sample.result.currency_code = "KZT";
  await send("commands/save", {
    ...cmd,
    default: {
      ...cmd.default,
      happyBody: JSON.stringify(sample),
      headers: [{ name: "X-Fixture", value: "qa" }],
    },
  });
  const res = await login();
  assert.equal(res.headers.get("X-Fixture"), "qa");
  const body = await res.json();
  assert.equal(body.id, "rx");
  assert.equal(body.result.currency_code, "KZT");
  assert.equal(body.result.route_host, "127.0.0.1:8501");
  const sessionId = body.result.session.session_id;
  assert.match(sessionId, /^[0-9a-f]{32}$/);
  assert.equal(
    (await call("getUser", { sessionId: "bad" })).error_code,
    "INVALID_SESSION",
  );
  for (const method of before.operations.filter((m) => m !== "getSession")) {
    const example = await read("trivio/examples/" + method);
    const result = await call(method, { sessionId });
    if (method.startsWith("print")) {
      assert.equal(
        Buffer.from(result.data, "base64").subarray(0, 2).toString(),
        "PK",
      );
      result.data = "{{zip}}";
    }
    assert.equal(result.result, true, method);
    if (method === "closeOrder") assert.equal(result.order.order_closed, 1);
    if (method === "getOrder") assert.ok(result.orderDetailed.order.order_id);
    if (method === "getUser") assert.ok(result.user.user_id);
    if (method === "getUsers") assert.ok(result.users[0].user_id);
    assert.deepEqual(result, example.result, method);
  }
  const count = (await snapshot()).sessions.length;
  const edited = structuredClone(sample);
  delete edited.id;
  delete edited.result.session.session_id;
  delete edited.result.route_host;
  edited.result.session.session_expire = "literal";
  const once = happyBody => send("commands/next", {
    ...cmd, default: { ...cmd.default, happyBody: JSON.stringify(happyBody) },
  });
  await once(edited);
  assert.deepEqual(await (await login()).json(), edited);
  delete edited.result.session;
  await once(edited);
  assert.deepEqual(await (await login()).json(), edited);
  assert.equal((await snapshot()).sessions.length, count);
  edited.result.session = {session_id:"custom-token"};
  await once(edited);
  assert.deepEqual(await (await login()).json(), edited);
  assert.equal((await call("getCountryList", {sessionId:"custom-token"})).result, true);
  await send("services", config);
  await send("commands/save", cmd);
  const get = before.commands.find(
    (c) => c.port === 8501 && c.method === "getUser",
  );
  const sampleUser = await read("trivio/examples/getUser");
  sampleUser.result.user.user_first_name = "Тест";
  await send("commands/next", {
    ...get,
    default: {
      ...get.default,
      mode: "happy",
      happyBody: JSON.stringify(sampleUser),
    },
  });
  assert.equal(
    (await call("getUser", { sessionId, userId: 8999 })).user.user_first_name,
    "Тест",
  );
  assert.equal(
    (await call("getUser", { sessionId, userId: 8999 })).error_code,
    "USER_NOT_FOUND",
  );
  await send("commands/save", {
    ...cmd,
    rules: [
      {
        name: "headers",
        when: [{ source: "body", field: "params.login", equalsValue: "qa" }],
        response: failure,
      },
    ],
  });
  assert.equal((await login()).headers.get("Retry-After"), "-1");
  await send("commands/save", cmd);
  await send("scenarios", {
    port: 8501,
    name: "headers",
    steps: [{ key: cmd.key, response: failure }],
  });
  await send("scenarios/8501/start?name=headers");
  assert.equal((await login()).headers.get("Retry-After"), "-1");
  await send("scenarios/8501/delete?name=headers");
  console.log("Response headers and 35 editable Trivio examples passed");
}
