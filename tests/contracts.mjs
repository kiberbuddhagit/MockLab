import assert from "node:assert/strict";

export async function contracts({
  call,
  sid,
  send,
  post,
  snapshot,
  rpc,
  ping,
}) {
  const state = await snapshot();
  const command = (m) => state.commands.find((c) => c.method === m);
  const ctrl = (port, action, name) =>
    send(
      "scenarios/" + port + "/" + action + "?name=" + encodeURIComponent(name),
    );
  const plan = {
    name: "parallel",
    port: 8502,
    tester: "A",
    steps: [
      {
        key: command("").key,
        response: { mode: "static", status: 503 },
        count: 3,
        chance: 100,
        jitter: 5,
      },
      {
        key: command("").key,
        response: { mode: "static", status: 410 },
        chance: 0,
      },
      { key: command("").key, response: { mode: "static", status: 429 } },
    ],
  };
  await send("scenarios", plan);
  const action = (a) => ctrl(8502, a, plan.name);
  await action("start");
  const req = async () =>
    (await fetch(ping, { headers: { "X-MockLab-Tester": "A" } })).status;
  assert.equal((await fetch(ping)).status, 200);
  await action("pause");
  assert.equal(await req(), 200);
  await action("resume");
  const codes = await Promise.all(Array.from({ length: 8 }, req));
  assert.equal(codes.filter((s) => s === 503).length, 3);
  assert.equal(codes.filter((s) => s === 429).length, 1);
  assert.equal(codes.filter((s) => s === 410).length, 0);
  assert.equal((await snapshot()).runs[0].status, "finished");
  await action("delete");
  await ctrl(8501, "capture", "initial");
  const methods = new Set(["getSession"]);
  const exec = async (method, params = {}) => {
    const result = await call(method, { sessionId: sid, ...params });
    assert.equal(result.result, true, method + ": " + result.error);
    methods.add(method);
    return result;
  };
  await send("data/8501", { strictUsers: true });
  assert.equal(
    (await call("setUser", { sessionId: sid, user: { user_id: 0 } }))
      .error_code,
    "BAD_USER",
  );
  const user = {
    user_id: 0,
    user_company_id: 7,
    user_country_id: 1,
    user_first_name: "Тест",
    user_last_name: "Пример",
    user_first_name_lat: "Test",
    user_last_name_lat: "Example",
    user_sex: "M",
    user_birthdate: "1999-01-02",
    user_tab_num: "RX-42",
    user_login: "fake",
  };
  await send("scenarios", {
    port: 8501,
    name: "lost",
    steps: [
      {
        key: command("setUser").key,
        response: { mode: "normal" },
        disconnect: true,
      },
    ],
  });
  await ctrl(8501, "start", "lost");
  await assert.rejects(
    post(rpc, { id: 20, method: "setUser", params: { sessionId: sid, user } }),
  );
  assert.equal(
    (await call("setUser", { sessionId: sid, user })).error_code,
    "DUPLICATE_USER",
  );
  const people = (await exec("getUsersByTabNum", { tabNum: "RX-42" })).users;
  assert.equal(people.length, 1);
  const userId = people[0].user_id;
  const edited = { ...user, user_id: userId };
  delete edited.user_login;
  assert.ok(!("user_login" in (await exec("setUser", { user: edited })).user));
  assert.equal((await exec("getUser", { userId })).user.user_id, userId);
  assert.equal(
    (await exec("getUsers", { users: { int: [userId] } })).users.length,
    1,
  );
  assert.equal(
    (await exec("getUserList", { companyId: 7, limit: 10 })).users.length,
    1,
  );
  await exec("sendSetPasswordEmail", { userId });
  const clone = await exec("cloneUser", { parentId: userId, companyId: 8 });
  await exec("attachUser", { parentId: userId, userId: clone.user_id });
  const dep = await exec("setGroup", {
    group: {
      employee_group_id: 0,
      employee_group_company_id: 7,
      employee_group_name: "QA",
    },
  });
  const groupId = dep.groups[0].employee_group_id;
  assert.equal(
    (await exec("groupsList", { companyId: [7], search: "QA" })).groups.length,
    1,
  );
  await exec("addUserToGroup", { groupId, userId });
  await exec("detachUser", { groupId, userId });
  await exec("setDocument", {
    userId,
    documentId: 0,
    documentNo: "TEST",
    documentType: "I",
  });
  assert.equal(
    (await exec("getDocumentList", { userId })).documents[0].document_no,
    "TEST",
  );
  await exec("setCard", { userId, cardId: 0, cardNumber: "fake" });
  await exec("setCompanyAnalytic", {
    analyticId: 0,
    analyticCompanyId: 7,
    analyticName: "Test",
  });
  await exec("getCompanyAnalyticsList", { companyId: 7 });
  await exec("setAnalyticMass", { userId, analytics: { useranalytic: [] } });
  await exec("setApprovalScheme", {
    approvalScheme: {
      approvalSchemes: [
        { approval_scheme_id: 0, approval_scheme_company_id: 7 },
      ],
    },
  });
  await exec("getApprovalSchemesList", { companyId: 7 });
  await exec("isPreApprovalNeeded", { userIds: { id: [userId] } });
  const orderId = (
    await exec("setOrderWithCityRestrictions", {
      orderId: 0,
      orderData: {
        orderCompanyId: 7,
        orderPayment: 0,
        orderContactPersonId: userId,
      },
    })
  ).order.order_id;
  await exec("setOrderPassengers", { orderId, userId, delete: 0 });
  await exec("setOrderApprove", { orderId, approve: 2 });
  assert.equal(
    (await exec("getOrderApprovalStatus", { orderId })).order_approve_status,
    2,
  );
  assert.equal(
    (await exec("getOrder", { orderId })).orderDetailed.order.order_id,
    orderId,
  );
  await exec("getOrdersApprovalInfo");
  await exec("getOrders");
  assert.equal((await exec("closeOrder", { orderId })).order.order_closed, 1);
  for (const method of ["printOrderZip", "printServiceZip"]) {
    const zip = await exec(method, { orderId, serviceId: 1 });
    assert.equal(
      Buffer.from(zip.data, "base64").subarray(0, 2).toString(),
      "PK",
    );
  }
  for (const method of [
    "getCountryList",
    "getAirlineList",
    "getTravelPolicyList",
  ])
    await exec(method);
  assert.equal(methods.size, 35);
  assert.deepEqual([...methods].sort(), state.operations.sort());
  await ctrl(8501, "restore", "initial");
  assert.equal(
    (await exec("getUsersByTabNum", { tabNum: "RX-42" })).users.length,
    0,
  );
  await ctrl(8501, "forget", "initial");
  console.log("35 Trivio operations, scenarios and restore passed");
}
