const text = document.getElementById("text");
const list = document.getElementById("list");
const keep = document.getElementById("keep");
const note = document.getElementById("note");
const add = document.getElementById("add");
let url = null;

chrome.tabs.query({ active: true, currentWindow: true }, ([tab]) => {
  if (!tab) return;
  url = tab.url;
  text.value = tab.title || "";
  text.select();
});

daylineCall("/lists")
  .then(r => r.lists.forEach(l => list.add(new Option(l, l))))
  .catch(() => { note.textContent = "Dayline isn't running. Open it, then try again."; });

async function send() {
  if (!text.value.trim()) { text.focus(); return; }
  add.disabled = true;
  note.textContent = "Adding…";
  try {
    const r = await daylineCall("/add", { text: text.value, url: keep.checked ? url : null, list: list.value || null });
    note.textContent = r.ok ? "Added “" + r.title + "”" : "Dayline couldn't add that.";
    if (r.ok) setTimeout(() => window.close(), 900);
  } catch (e) {
    note.textContent = "Dayline isn't running. Open it, then try again.";
  }
  add.disabled = false;
}

add.addEventListener("click", send);
text.addEventListener("keydown", e => { if (e.key === "Enter") send(); });
