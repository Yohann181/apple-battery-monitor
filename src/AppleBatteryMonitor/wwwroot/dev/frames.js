"use strict";
const params = new URLSearchParams(location.search);
const list = (params.get("s") || "live:System,charging:Dark,low:System,critical:Dark").split(",");
const grid = document.getElementById("grid");
for (const item of list) {
  const [scenario, theme = "System", page = ""] = item.split(":");
  const fig = document.createElement("figure");
  const cap = document.createElement("figcaption");
  cap.textContent = `${scenario} · ${theme}${page ? " · " + page : ""}`;
  const frame = document.createElement("iframe");
  frame.src = `../index.html?scenario=${scenario}&theme=${theme}${page ? "&page=" + page : ""}`;
  fig.append(cap, frame);
  grid.append(fig);
}
