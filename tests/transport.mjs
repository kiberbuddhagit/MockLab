import assert from "node:assert/strict";
import net from "node:net";
import tls from "node:tls";
import { X509Certificate } from "node:crypto";

export const machine = "mocklab-" + process.pid + ".example.test";

export async function transport({ root, set, recorded, call }) {
  const certificate = async () => new X509Certificate(Buffer.from(await (await fetch(root + "api/certificate")).arrayBuffer()));
  const first = await certificate();
  assert.ok(first.checkHost(machine));
  assert.ok(first.checkHost("localhost"));
  const renew = await fetch(root + "api/certificate/renew", {method:"POST", headers:{"X-MockLab":"1"}});
  assert.equal(renew.status, 200);
  const next = await certificate();
  assert.notEqual(first.fingerprint256, next.fingerprint256);
  const ca = next.toString();
  function raw(secure, login = false) {
    return new Promise((resolve, reject) => {
      const port = (secure ? 9500 : 8500) + (login ? 1 : 2);
      const opts = { host: "127.0.0.1", port };
      const socket = secure ? tls.connect({ ...opts, servername: machine, ca }) : net.connect(opts);
      const body = login ? JSON.stringify({method:"getSession",id:"rx",params:{login:"qa",password:"test"}}) : "";
      const request = login ? "POST /api/clientapi/json" : "GET /ping";
      let data = "";
      socket.setTimeout(5000, () => socket.destroy(Error("timeout")));
      socket.on("error", reject).on("data", chunk => data += chunk).on("end", () => resolve(data));
      socket.write(request + " HTTP/1.1\r\nHost: " + machine + ":" + port +
        "\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: " + Buffer.byteLength(body) + "\r\n\r\n" + body);
    });
  }
  for (const secure of [false, true]) {
    for (const status of [2000, "", "oops", "-1", "000"]) {
      await set("", "static", { status, body: "literal", headers: [{name:"Retry-After",value:"-1"}] });
      const wire = await raw(secure);
      assert.equal(wire.split("\r\n")[0], "HTTP/1.1 " + status + " ");
      assert.match(wire, /Retry-After: -1\r\n/i);
      assert.ok(wire.endsWith("\r\n\r\nliteral"));
      await recorded(e => e.port === 8502 && e.status === String(status));
    }
    assert.ok((await raw(secure)).startsWith("HTTP/1.1 200 OK"));
  }
  await set("getSession", "happy", { status:"2000" });
  const reply = await raw(true, true);
  assert.equal(reply.split("\r\n")[0], "HTTP/1.1 2000 ");
  const {result} = JSON.parse(reply.split("\r\n\r\n")[1]);
  assert.equal(result.route_host, machine + ":9501");
  assert.equal((await call("getCountryList", {sessionId:result.session.session_id})).result, true);
  console.log("Literal HTTP and TLS status lines, certificate and shared session passed");
}
