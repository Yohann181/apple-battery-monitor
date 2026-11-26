// Apple Battery Monitor — interface logic.
// The C# host pushes the whole state as JSON ("state" messages); the page renders it and sends
// user commands back. No framework, no network: everything is served from the executable.
"use strict";

(() => {
  const $ = (id) => document.getElementById(id);
  const host = window.chrome && window.chrome.webview;

  /** Sends a command to the C# host. */
  function send(type, payload = {}) {
    const message = JSON.stringify({ type, ...payload });
    if (host) host.postMessage(message);
    else if (window.__abmMock) window.__abmMock.receive(JSON.parse(message));
  }

  // ------------------------------------------------------------------ state

  let state = null;
  let clockSkew = 0; // host time − local time, so relative times match the host's clock
  let shownPercent = null;
  let currentPage = "main";

  const KIND_LABEL = { Trackpad: "Trackpad", Mouse: "Souris", Keyboard: "Clavier" };
  const TRANSPORT_LABEL = { Bluetooth: "Bluetooth", BluetoothLowEnergy: "Bluetooth LE", Usb: "USB", Unknown: "—" };

  function now() {
    return Date.now() + clockSkew;
  }

  // ------------------------------------------------------------------ time formatting

  const timeFormat = new Intl.DateTimeFormat("fr-FR", { hour: "2-digit", minute: "2-digit" });
  const dayFormat = new Intl.DateTimeFormat("fr-FR", { day: "numeric", month: "short" });

  /** "à l'instant", "il y a 12 s", "il y a 5 min", "il y a 3 h", "hier à 22:14", "le 24 nov. à 22:14". */
  function relative(iso) {
    if (!iso) return "—";
    const t = Date.parse(iso);
    if (Number.isNaN(t)) return "—";
    const s = Math.round((now() - t) / 1000);
    if (s < 5) return "à l'instant";
    if (s < 60) return `il y a ${s} s`;
    const m = Math.floor(s / 60);
    if (m < 60) return `il y a ${m} min`;
    const h = Math.floor(m / 60);
    const date = new Date(t);
    const today = new Date(now());
    if (h < 12 && date.getDate() === today.getDate()) return `il y a ${h} h`;
    const yesterday = new Date(now() - 86400000);
    if (date.toDateString() === today.toDateString()) return `aujourd'hui à ${timeFormat.format(date)}`;
    if (date.toDateString() === yesterday.toDateString()) return `hier à ${timeFormat.format(date)}`;
    return `le ${dayFormat.format(date)} à ${timeFormat.format(date)}`;
  }

  function untilText(iso) {
    if (!iso) return null;
    const s = Math.round((Date.parse(iso) - now()) / 1000);
    if (s <= 1) return "en cours…";
    if (s < 60) return `dans ${s} s`;
    return `dans ${Math.round(s / 60)} min`;
  }

  // ------------------------------------------------------------------ illustrations

  let svgSerial = 0;

  /** Clones an illustration template with unique gradient ids (ids must not collide across clones). */
  function illustration(kind) {
    const template = $(`tpl-${(kind || "Trackpad").toLowerCase()}`) || $("tpl-trackpad");
    const fragment = template.content.cloneNode(true);
    const suffix = `-${++svgSerial}`;
    fragment.querySelectorAll("[id]").forEach((el) => { el.id += suffix; });
    fragment.querySelectorAll("*").forEach((el) => {
      for (const attr of ["fill", "stroke"]) {
        const v = el.getAttribute(attr);
        if (v && v.startsWith("url(#")) el.setAttribute(attr, v.replace(/\)$/, `${suffix})`));
      }
    });
    return fragment;
  }

  function setIllustration(container, kind) {
    if (container.dataset.rendered === kind) return;
    container.replaceChildren(illustration(kind));
    container.dataset.rendered = kind;
    container.dataset.kind = kind;
  }

  // ------------------------------------------------------------------ number animation

  function animatePercent(target) {
    const el = $("percent-value");
    if (target == null) {
      el.textContent = "—";
      $("percent-unit").hidden = true;
      shownPercent = null;
      return;
    }

    $("percent-unit").hidden = false;
    const from = shownPercent == null ? Math.max(0, target - 12) : shownPercent;
    shownPercent = target;
    if (from === target) {
      el.textContent = String(target);
      return;
    }

    const start = performance.now();
    const duration = 700;
    const step = (t) => {
      const p = Math.min(1, (t - start) / duration);
      const eased = 1 - Math.pow(1 - p, 3);
      el.textContent = String(Math.round(from + (target - from) * eased));
      if (p < 1 && shownPercent === target) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  }

  // ------------------------------------------------------------------ rendering: main page

  function primaryDevice() {
    if (!state || !state.devices.length) return null;
    return state.devices.find((d) => d.id === state.primaryId) || state.devices[0];
  }

  function connectionText(d) {
    switch (d.connection) {
      case "Connected": return `Connecté · ${TRANSPORT_LABEL[d.transport] || "Bluetooth"}`;
      case "Disconnected": return state.radio === "Off" ? "Bluetooth désactivé" : "Déconnecté";
      default: return "Recherche…";
    }
  }

  function powerText(d) {
    if (d.freshness !== "Live" || !d.reading) return "";
    switch (d.reading.power) {
      case "Charging": return "En charge";
      case "Charged": return "Chargé";
      case "OnBattery": return "Sur batterie";
      default: return "";
    }
  }

  function freshnessText(d) {
    const r = d.reading;
    switch (d.freshness) {
      case "Live": return "";
      case "Stale": return `Pas de mesure récente — dernière ${relative(r.at)}`;
      case "LastKnown":
        return d.connection === "Disconnected"
          ? `Dernière valeur connue, ${relative(r.at)}`
          : `Valeur de la session précédente (${relative(r.at)}) — mesure en cours…`;
      default:
        if (d.connection === "Disconnected") return "Aucune mesure pour l'instant";
        return d.issue === "None" || d.issue === "NotResponding" ? "Lecture du niveau en cours…" : "Niveau indisponible pour le moment";
    }
  }

  function sourceText(d) {
    if (!d.reading) return "—";
    return d.reading.source === "DriverProperty" ? "Valeur du pilote" : "Mesure directe";
  }

  const NOTICES = {
    BluetoothOff: { tone: "warning", title: "Bluetooth désactivé", text: "Activez le Bluetooth de Windows pour suivre la batterie.", action: ["Paramètres Bluetooth", "openBluetoothSettings"] },
    NotResponding: { tone: "info", title: "L'appareil ne répond pas", text: "Il est peut-être en veille : une nouvelle tentative est faite automatiquement. Touchez-le pour le réveiller." },
    ReadFailing: { tone: "warning", title: "Lecture impossible pour le moment", text: "Windows renvoie une erreur à chaque tentative. Si cela persiste, exportez un diagnostic.", action: ["Exporter un diagnostic", "exportDiagnostics"] },
    BatteryReportUnavailable: { tone: "warning", title: "Batterie non accessible", text: "Un pilote installé pour ce trackpad (gestes, Boot Camp…) masque l'information de batterie à Windows. Si ce pilote publie le niveau, il s'affichera ici automatiquement.", action: ["Exporter un diagnostic", "exportDiagnostics"] },
    DriverValue: { tone: "info", title: "Niveau fourni par votre pilote", text: "Votre pilote de trackpad publie le niveau à Windows (actualisé environ chaque minute). L'état de charge n'est pas disponible par ce biais." },
    UsbNotReadable: { tone: "info", title: "Branché en USB", text: "Windows ne donne pas accès à la batterie par le câble. Le trackpad se recharge ; le niveau réapparaîtra en Bluetooth." },
    NoHidInterface: { tone: "info", title: "En attente de Windows", text: "L'appareil est connecté mais Windows n'a pas encore exposé ses interfaces HID." },
  };

  function renderNotice(d) {
    const notice = $("notice");
    let spec = d ? NOTICES[d.issue] : null;
    if (!d && state && (state.radio === "Off" || state.radio === "Missing")) {
      spec = state.radio === "Missing"
        ? { tone: "warning", title: "Aucun adaptateur Bluetooth", text: "Ce PC ne semble pas disposer de Bluetooth, ou son pilote n'est pas installé." }
        : NOTICES.BluetoothOff;
    }

    if (!spec) {
      notice.hidden = true;
      notice.dataset.key = "";
      return;
    }

    const key = `${d ? d.issue : state.radio}`;
    if (notice.dataset.key === key && !notice.hidden) return; // avoid replaying the animation
    notice.dataset.key = key;
    notice.dataset.tone = spec.tone;
    $("notice-title").textContent = spec.title;
    $("notice-text").textContent = spec.text;
    const action = $("notice-action");
    if (spec.action) {
      action.hidden = false;
      action.textContent = spec.action[0];
      action.dataset.command = spec.action[1];
    } else {
      action.hidden = true;
    }
    notice.hidden = false;
  }

  function renderMain() {
    const d = primaryDevice();
    $("hero").hidden = !d;
    $("battery-card").hidden = !d;
    $("empty").hidden = !!d;

    if (!d) {
      const empty = document.querySelector("#empty .illustration");
      setIllustration(empty, "Trackpad");
      renderNotice(null);
      $("others").hidden = true;
      $("footer-meta").textContent = "";
      scheduleSizeReport();
      return;
    }

    setIllustration($("illustration"), d.kind);
    $("hero").classList.toggle("is-disconnected", d.connection !== "Connected");
    $("device-name").textContent = d.name;
    $("device-name").title = d.name;
    $("device-model").textContent = d.name === d.model ? `Apple · ${KIND_LABEL[d.kind] || ""}` : d.model;
    $("status-pill").dataset.state = d.connection;
    $("status-text").textContent = connectionText(d);

    const card = $("battery-card");
    card.dataset.band = d.band;
    card.dataset.freshness = d.freshness;
    card.dataset.power = d.freshness === "Live" && d.reading ? d.reading.power : "";
    card.classList.toggle("is-reading", d.freshness !== "Live" && d.connection === "Connected" && (d.issue === "None" || d.issue === "NotResponding"));

    const level = d.reading ? d.reading.percent : null;
    animatePercent(level);
    $("meter-fill").style.width = `${level == null ? 0 : Math.max(2, level)}%`;
    $("meter").setAttribute("aria-valuenow", level == null ? "" : String(level));
    $("meter").setAttribute("aria-valuetext", level == null ? "Inconnu" : `${level} %${d.freshness === "Live" ? "" : " (valeur ancienne)"}`);
    $("power-text").textContent = powerText(d);
    renderTimes();
    renderNotice(d);
    renderOthers(d);
    scheduleSizeReport();
  }

  // ------------------------------------------------------------------ window height

  // The host sizes its window to the main page's natural height (within limits); the settings
  // page reuses that height and scrolls.
  let lastReportedHeight = 0;
  let sizeFrame = 0;

  function scheduleSizeReport() {
    cancelAnimationFrame(sizeFrame);
    sizeFrame = requestAnimationFrame(() => {
      const page = $("page-main");
      const scroll = $("main-scroll");
      const chrome = page.offsetHeight - scroll.clientHeight;
      const desired = Math.ceil(chrome + scroll.scrollHeight + 2);
      if (Math.abs(desired - lastReportedHeight) > 2) {
        lastReportedHeight = desired;
        send("size", { height: desired });
      }
    });
  }

  /** The parts that change every second. */
  function renderTimes() {
    const d = primaryDevice();
    if (!d) return;
    $("freshness").textContent = freshnessText(d);
    $("fact-reading").textContent = d.reading ? relative(d.reading.at) : "—";
    $("fact-connection").textContent = d.connection === "Connected"
      ? (TRANSPORT_LABEL[d.transport] || "Bluetooth") + (d.address ? ` · ${d.address.slice(-5)}` : "")
      : d.connection === "Disconnected" ? "Déconnecté" : "—";
    $("fact-source").textContent = sourceText(d);

    const next = d.connection === "Connected" ? untilText(d.nextPollAt) : null;
    $("footer-meta").textContent = next ? `Prochaine mesure ${next}` : "";
  }

  function renderOthers(primary) {
    const others = state.devices.filter((d) => d.id !== primary.id);
    $("others").hidden = others.length === 0;
    const list = $("others-list");
    list.replaceChildren(...others.map((d) => {
      const row = document.createElement("button");
      row.type = "button";
      row.className = "device-row";
      row.title = "Afficher cet appareil";
      row.addEventListener("click", () => send("setPrimary", { id: d.id }));

      const text = document.createElement("div");
      text.className = "row-text";
      const title = document.createElement("span");
      title.className = "row-title";
      title.textContent = d.name;
      if (d.support === "Experimental") {
        const badge = document.createElement("span");
        badge.className = "badge";
        badge.textContent = "Expérimental";
        title.append(badge);
      }
      const sub = document.createElement("span");
      sub.className = "row-sub";
      sub.textContent = d.connection === "Connected" ? d.model : `${d.model} · déconnecté`;
      text.append(title, sub);

      const battery = document.createElement("div");
      battery.className = "mini-battery";
      battery.dataset.band = d.band;
      battery.classList.toggle("is-muted", d.freshness !== "Live");
      const meter = document.createElement("span");
      meter.className = "mini-meter";
      const fill = document.createElement("i");
      fill.style.width = `${d.reading ? d.reading.percent : 0}%`;
      meter.append(fill);
      const value = document.createElement("span");
      value.textContent = d.reading ? `${d.reading.percent} %` : "—";
      battery.append(value, meter);

      row.append(text, battery);
      return row;
    }));
  }

  // ------------------------------------------------------------------ rendering: settings

  let pendingSettings = null; // optimistic copy while the host has not confirmed

  function settings() {
    return pendingSettings || state.settings;
  }

  function setSwitch(el, on, disabled = false) {
    el.setAttribute("aria-checked", on ? "true" : "false");
    el.disabled = disabled;
  }

  function setSegmented(group, value) {
    const buttons = [...group.querySelectorAll("button")];
    let thumb = group.querySelector(".thumb");
    if (!thumb) {
      thumb = document.createElement("span");
      thumb.className = "thumb";
      group.prepend(thumb);
    }
    const index = Math.max(0, buttons.findIndex((b) => b.dataset.value === String(value)));
    buttons.forEach((b, i) => b.setAttribute("aria-checked", i === index ? "true" : "false"));
    const target = buttons[index];
    thumb.style.width = `${target.offsetWidth}px`;
    thumb.style.transform = `translateX(${target.offsetLeft - 2}px)`;
  }

  const LIMITS = {
    warning: (n) => [n.important.percent + 1, 50],
    important: (n) => [n.critical.percent + 1, n.warning.percent - 1],
    critical: (n) => [1, n.important.percent - 1],
  };

  function renderSettings() {
    const s = settings();
    const n = s.notifications;
    setSwitch($("set-notify"), n.enabled);
    const blocked = state.notificationsBlocked;
    $("notify-sub").textContent = blocked ? `Attention : notifications ${blocked}` : "Notifications Windows natives";
    $("notify-sub").classList.toggle("is-warning", !!blocked);
    document.querySelector(".group").classList.toggle("is-disabled", !n.enabled);

    for (const level of ["warning", "important", "critical"]) {
      const row = document.querySelector(`.threshold[data-level="${level}"]`);
      const t = n[level];
      row.classList.toggle("is-off", !t.enabled);
      row.querySelector(".step-value").textContent = `${t.percent} %`;
      const [min, max] = LIMITS[level](n);
      row.querySelector('[data-delta="-1"]').disabled = t.percent <= min;
      row.querySelector('[data-delta="1"]').disabled = t.percent >= max;
      setSwitch(row.querySelector(".switch"), t.enabled);
    }

    const a = state.autostart;
    setSwitch($("set-autostart"), a.enabled, !a.available);
    $("autostart-sub").textContent = !a.available
      ? "Disponible une fois l'application installée"
      : a.blockedByTaskManager
        ? "Désactivé dans le Gestionnaire des tâches — l'activer ici le réautorise"
        : "Discret, dans la zone de notification";

    setSegmented($("set-interval"), s.pollIntervalSeconds);
    setSegmented($("set-theme"), s.theme);
    setSegmented($("set-tray"), s.trayIcon);
    setSwitch($("set-experimental"), s.showExperimentalDevices);
    $("about-version").textContent = state.app.version;
  }

  function updateSettings(mutate) {
    const copy = JSON.parse(JSON.stringify(settings()));
    mutate(copy);
    pendingSettings = copy;
    applyTheme(copy.theme);
    renderSettings();
    send("setSettings", { settings: copy });
  }

  // ------------------------------------------------------------------ theme

  const darkQuery = window.matchMedia("(prefers-color-scheme: dark)");

  function applyTheme(preference) {
    const root = document.documentElement;
    root.dataset.theme = preference || "System";
    const dark = preference === "Dark" || ((preference || "System") === "System" && darkQuery.matches);
    root.dataset.effective = dark ? "dark" : "light";
  }

  darkQuery.addEventListener("change", () => applyTheme(state ? settings().theme : "System"));

  // ------------------------------------------------------------------ pages

  function showPage(name) {
    if (currentPage === name) return;
    currentPage = name;
    const main = $("page-main");
    const prefs = $("page-settings");
    const toSettings = name === "settings";
    main.classList.toggle("is-current", !toSettings);
    main.classList.toggle("is-behind", toSettings);
    prefs.classList.toggle("is-current", toSettings);
    main.inert = toSettings;
    prefs.inert = !toSettings;
    if (toSettings) {
      $("settings-scroll").scrollTop = 0;
      requestAnimationFrame(renderSettings); // segmented thumbs need layout
      setTimeout(() => $("btn-back").focus({ preventScroll: true }), 300);
    } else {
      setTimeout(() => $("btn-settings").focus({ preventScroll: true }), 300);
    }
  }

  let toastTimer = 0;
  function toast(text) {
    const el = $("toast");
    el.textContent = text;
    el.classList.add("is-visible");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.remove("is-visible"), 2600);
  }

  // ------------------------------------------------------------------ messages from the host

  function receive(message) {
    switch (message.type) {
      case "state": {
        const first = state == null;
        state = message;
        clockSkew = message.now ? Date.parse(message.now) - Date.now() : 0;
        pendingSettings = null;
        applyTheme(state.settings.theme);
        renderMain();
        if (currentPage === "settings" || first) renderSettings();
        document.body.dataset.ready = "true";
        break;
      }
      case "shown":
        showPage("main");
        replayOpenAnimation();
        renderTimes();
        break;
      case "toast":
        toast(message.text);
        break;
      case "openSettings":
        showPage("settings");
        break;
      default:
        break;
    }
  }

  function replayOpenAnimation() {
    const app = $("app");
    app.classList.remove("is-opening");
    void app.offsetWidth; // restart the CSS animation
    app.classList.add("is-opening");
  }

  if (host) {
    host.addEventListener("message", (event) => receive(typeof event.data === "string" ? JSON.parse(event.data) : event.data));
  }
  window.__abmReceive = receive; // used by the development preview only

  // ------------------------------------------------------------------ events

  $("btn-settings").addEventListener("click", () => showPage("settings"));
  $("btn-back").addEventListener("click", () => showPage("main"));
  $("btn-refresh").addEventListener("click", (e) => {
    const btn = e.currentTarget;
    btn.classList.remove("is-spinning");
    void btn.offsetWidth;
    btn.classList.add("is-spinning");
    send("refresh");
  });
  $("btn-bluetooth").addEventListener("click", () => send("openBluetoothSettings"));
  $("btn-empty-bt").addEventListener("click", () => send("openBluetoothSettings"));
  $("notice-action").addEventListener("click", (e) => send(e.currentTarget.dataset.command));

  $("set-notify").addEventListener("click", () => updateSettings((s) => { s.notifications.enabled = !s.notifications.enabled; }));
  document.querySelectorAll(".threshold").forEach((row) => {
    const level = row.dataset.level;
    row.querySelectorAll(".step").forEach((btn) => btn.addEventListener("click", () => updateSettings((s) => {
      const n = s.notifications;
      const [min, max] = LIMITS[level](n);
      n[level].percent = Math.min(max, Math.max(min, n[level].percent + Number(btn.dataset.delta)));
    })));
    row.querySelector(".switch").addEventListener("click", () => updateSettings((s) => { s.notifications[level].enabled = !s.notifications[level].enabled; }));
  });

  $("set-autostart").addEventListener("click", () => {
    const enabled = $("set-autostart").getAttribute("aria-checked") !== "true";
    setSwitch($("set-autostart"), enabled);
    send("setAutostart", { enabled });
  });

  for (const [id, key, parse] of [["set-interval", "pollIntervalSeconds", Number], ["set-theme", "theme", String], ["set-tray", "trayIcon", String]]) {
    $(id).querySelectorAll("button").forEach((btn) => btn.addEventListener("click", () => updateSettings((s) => { s[key] = parse(btn.dataset.value); })));
  }

  $("set-experimental").addEventListener("click", () => updateSettings((s) => { s.showExperimentalDevices = !s.showExperimentalDevices; }));
  $("btn-test-notification").addEventListener("click", () => send("testNotification"));
  $("btn-diagnostics").addEventListener("click", () => send("exportDiagnostics"));
  $("btn-logs").addEventListener("click", () => send("openLogs"));
  $("btn-quit").addEventListener("click", () => send("quit"));

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      e.preventDefault();
      if (currentPage === "settings") showPage("main");
      else send("close");
    }
  });

  // Keyboard users can toggle switches with Space/Enter natively (they are buttons).
  document.addEventListener("contextmenu", (e) => e.preventDefault());

  // Relative times tick while the window is visible.
  setInterval(() => {
    if (document.visibilityState === "visible" && state) renderTimes();
  }, 1000);

  applyTheme("System");
  if (document.fonts && document.fonts.ready) document.fonts.ready.then(() => { if (state) scheduleSizeReport(); });

  if (host) {
    send("ready");
  } else {
    // Development preview in a regular browser (never happens inside the application).
    const script = document.createElement("script");
    script.src = "dev/mock.js";
    document.head.append(script);
  }
})();
