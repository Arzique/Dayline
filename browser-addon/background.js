importScripts("dayline.js");

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.create({ id: "selection", title: "Add “%s” to Dayline", contexts: ["selection"] });
  chrome.contextMenus.create({ id: "link", title: "Add this link to Dayline", contexts: ["link"] });
  chrome.contextMenus.create({ id: "page", title: "Add this page to Dayline", contexts: ["page"] });
});

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  let text, url;
  if (info.menuItemId === "selection") { text = info.selectionText; url = tab && tab.url; }
  else if (info.menuItemId === "link") { text = info.linkText || info.linkUrl; url = info.linkUrl; }
  else { text = tab && tab.title; url = tab && tab.url; }
  try {
    const r = await daylineCall("/add", { text, url });
    badge(r.ok ? "✓" : "!", r.ok ? "#3a7d44" : "#b3261e");
  } catch (e) {
    badge("!", "#b3261e");
  }
});

function badge(text, color) {
  chrome.action.setBadgeBackgroundColor({ color });
  chrome.action.setBadgeText({ text });
  setTimeout(() => chrome.action.setBadgeText({ text: "" }), 2500);
}
