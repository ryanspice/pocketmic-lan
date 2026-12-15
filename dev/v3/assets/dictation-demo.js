(() => {
  "use strict";

  const note = "Meet me at the dock at sunrise.\nI’ll bring the coffee.\nYou bring the canoe.";
  const levels = [
    6, 9, 16, 27, 39, 25, 19, 10, 7, 14, 23, 42, 33, 56, 68,
    46, 27, 40, 28, 18, 9, 6, 12, 21, 33, 50, 32, 23, 37, 19,
    12, 6, 8, 15, 24, 34, 21, 11, 6
  ];
  const wave = levels.map((height, i) =>
    `<rect x="${i * 7}" y="${35 - height / 2}" width="4" height="${height}" rx="2"
      fill="hsl(${217 + i * 1.17}, 90%, 57%)"
      style="animation-delay:-${i * 93}ms;animation-duration:${880 + (i % 7) * 52}ms"/>`
  ).join("");

  function mount(root) {
    root.innerHTML = `
      <div class="dd-window">
        <div class="dd-chrome" aria-hidden="true">
          <span class="dd-notepad"></span>
          <span class="dd-tab">Weekend.txt
            <svg viewBox="0 0 16 16"><path d="M4 4l8 8m0-8-8 8"/></svg>
          </span>
          <svg viewBox="0 0 16 16"><path d="M2 8h12M8 2v12"/></svg>
          <svg viewBox="0 0 16 16"><path d="M2 8h12"/></svg>
          <svg viewBox="0 0 16 16"><rect x="3" y="3" width="10" height="10" rx="1"/></svg>
          <svg viewBox="0 0 16 16"><path d="M3 3l10 10m0-10L3 13"/></svg>
        </div>
        <div class="dd-paper">
          <div class="dd-heading">Saturday plans</div>
          <div class="dd-entry">
            <div class="dd-preview" aria-hidden="true"></div>
            <textarea rows="3" aria-label="Editable sample note. Replay shows your text."
              autocomplete="off" spellcheck="false"></textarea>
          </div>
        </div>
      </div>
      <button class="dd-player" type="button">
        <span class="dd-mic" aria-hidden="true">
          <svg viewBox="0 0 32 32">
            <rect x="11" y="2" width="10" height="18" rx="5" fill="currentColor"/>
            <path d="M6.5 14.5a9.5 9.5 0 0 0 19 0M16 24v5M12 29h8"
              fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round"/>
          </svg>
        </span>
        <svg class="dd-wave" viewBox="0 0 270 70" aria-hidden="true">${wave}</svg>
        <span class="dd-action" aria-hidden="true">
          <svg viewBox="0 0 24 24" fill="currentColor">
            <path class="dd-pause" d="M5 4h5v16H5zm9 0h5v16h-5z"/>
            <path class="dd-play" d="M6 3.5v17L21 12z"/>
            <path class="dd-replay" d="M4 4v6h6M4.5 10a8 8 0 1 1 .8 6"
              stroke="currentColor" fill="none" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/>
          </svg>
        </span>
      </button>`;

    const editor = root.querySelector("textarea");
    const preview = root.querySelector(".dd-preview");
    const button = root.querySelector(".dd-player");
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
    let autoStart = !reduced.matches;
    let visible = !("IntersectionObserver" in window);
    let lines, index, timer;

    function show(text) {
      preview.textContent = text;
      preview.scrollTop = preview.scrollHeight;
    }

    function state(value, action) {
      root.dataset.state = value;
      button.title = action + " dictation demo";
      button.setAttribute("aria-label", button.title);
    }

    // Keep the real editor intact. Only the illustration receives timed phrases.
    function finish() {
      clearTimeout(timer);
      state("finished", "Replay");
      show(editor.value);
      button.disabled = !editor.value.trim();
    }

    function advance() {
      index++;
      if (index === lines.length) return finish();
      show(lines.slice(0, index).join("\n"));
      schedule();
    }

    function schedule() {
      clearTimeout(timer);
      if (visible && !document.hidden && root.dataset.state === "playing") {
        timer = setTimeout(advance, index ? 1850 : 800);
      }
    }

    function play(initial = false) {
      autoStart = false;
      if (root.dataset.state === "finished") {
        lines = editor.value.split("\n");
        index = 0;
        show("");
      }
      state("playing", "Pause");
      if (initial) advance();
      else schedule();
    }

    function sync() {
      const active = visible && !document.hidden;
      root.classList.toggle("dd-visible", active);
      if (active && autoStart) play(true);
      else schedule();
    }

    editor.value = note;
    finish();
    editor.addEventListener("focus", () => {
      autoStart = false;
      finish();
    });
    editor.addEventListener("input", finish);
    button.addEventListener("click", () => {
      if (document.activeElement === editor) editor.blur();
      if (root.dataset.state === "playing") {
        clearTimeout(timer);
        state("paused", "Resume");
      } else {
        play();
      }
    });
    reduced.addEventListener("change", () => {
      if (reduced.matches) {
        autoStart = false;
        finish();
      }
    });
    document.addEventListener("visibilitychange", sync);
    if ("IntersectionObserver" in window) {
      new IntersectionObserver(([entry]) => {
        visible = entry.intersectionRatio >= 0.35;
        sync();
      }, { threshold: 0.35 }).observe(root);
    } else {
      sync();
    }
  }

  function init() {
    document.querySelectorAll(".dictation-demo").forEach(mount);
  }
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init);
  else init();
})();
