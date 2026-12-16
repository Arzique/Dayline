// Talks to Dayline on this PC. Dayline only answers browser add-ons that send this header.
const DAYLINE = "http://127.0.0.1:47613";

// Always POST: the browser only sends its Origin with a POST, and Dayline checks it.
async function daylineCall(path, body) {
  const res = await fetch(DAYLINE + path, {
    method: "POST",
    headers: { "X-Dayline": "1", "Content-Type": "application/json" },
    body: JSON.stringify(body || {}),
  });
  if (!res.ok) throw new Error("Dayline said no (" + res.status + ").");
  return res.json();
}
