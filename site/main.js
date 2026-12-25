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
const shots = document.querySelectorAll("[data-shot]");
const image = document.getElementById("shot");
for (const button of shots) {
  button.addEventListener("click", () => {
    for (const item of shots) item.setAttribute("aria-pressed", String(item === button));
    image.src = button.dataset.shot + ".jpg";
    image.alt = button.querySelector("strong").textContent;
    document.getElementById("zoom").href = image.src;
  });
}
