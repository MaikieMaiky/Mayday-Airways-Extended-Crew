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
