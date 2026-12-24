"use strict";
const buttons = document.querySelectorAll("[data-role]");
for (const button of buttons) {
  button.addEventListener("click", () => {
    for (const option of buttons) {
      option.setAttribute("aria-pressed", String(option === button));
      document.getElementById(option.dataset.role).hidden = option !== button;
    }
  });
}
const copy = document.getElementById("copy");
copy.addEventListener("click", async () => {
  const digest = document.getElementById("digest");
  try {
    await navigator.clipboard.writeText(digest.textContent);
    copy.textContent = "已复制";
  } catch {
    const range = document.createRange();
    range.selectNodeContents(digest);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    copy.textContent = "请手动复制";
  }
});
