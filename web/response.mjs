export const statuses = {
  200: "OK",
  201: "Created",
  202: "Accepted",
  204: "No Content",
  301: "Moved Permanently",
  302: "Found",
  304: "Not Modified",
  400: "Bad Request",
  401: "Unauthorized",
  403: "Forbidden",
  404: "Not Found",
  405: "Method Not Allowed",
  408: "Request Timeout",
  409: "Conflict",
  422: "Unprocessable Entity",
  429: "Too Many Requests",
  500: "Internal Server Error",
  502: "Bad Gateway",
  503: "Service Unavailable",
  504: "Gateway Timeout",
};
export const noBody = (code) => ["204", "205", "304"].includes(String(code));
export function example(code, html = false) {
  if (noBody(code)) return "";
  const title = statuses[code] || "Response";
  if (html) {
    const safe = String(code)
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;");
    return `<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><title>${safe} ${title}</title></head>
<body>
  <h1>${safe} ${title}</h1>
  <hr>
  <p>MockLab</p>
</body>
</html>`;
  }
  return JSON.stringify(
    Number(code) >= 400 ? { error: title } : { status: title },
    null,
    2,
  );
}
export function providerExample(mode, method, sample) {
  const denied = mode === "deny";
  if (denied || (mode === "invalid" && method !== "getSession"))
    return JSON.stringify(
      {
        id: "{{body.id}}",
        result: {
          result: false,
          error: denied
            ? "Неверный логин или пароль"
            : "Сессия недействительна",
          error_code: denied ? "AUTH_FAILED" : "INVALID_SESSION",
          locale: "ru",
          currency_code: "RUB",
        },
      },
      null,
      2,
    );
  return sample;
}
