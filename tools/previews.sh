#!/usr/bin/env bash
# Renders the app's screens and widgets to PNGs with sample data, for checking the UI without a desktop.
#   tools/previews.sh <path to Dayline or Dayline.dll> <out folder>
set -u
app="$1"; out="$2"; mkdir -p "$out"
run() { if [[ "$app" == *.dll ]]; then dotnet "$app" "$@"; else "$app" "$@"; fi; }
ics="tests/Dayline.Tests/classes.ics;tests/Dayline.Tests/personal.ics"
due="HW 3 due 11:59;Statics exam fri;Quiz 3 tomorrow;Lab report thu 5pm"
now="2026-11-04T10:30"
export DAYLINE_HOME="$(mktemp -d)"
common=(--ics "$ics" --now "$now" --due "$due")
for skin in classic notebook departures dial lyceum cards route chalk strip; do
  for mode in light dark; do
    run --preview "$out/widget-$skin-$mode.png" --skin $skin --theme $mode "${common[@]}" || echo "failed widget $skin $mode"
  done
  run --preview "$out/compact-$skin.png" --skin $skin --theme light --compact "${common[@]}" || echo "failed compact $skin"
done
for page in today week todo todo-form todo-typing due courses study habits habits-form habits-typing review widgets settings welcome1; do
  run --preview "$out/app-$page.png" --app $page --skin lyceum --theme dark "${common[@]}" || echo "failed app $page"
done
for layout in desk launcher; do
  run --preview "$out/layout-$layout.png" --app today --layout $layout --skin notebook --theme light "${common[@]}" || echo "failed layout $layout"
done
run --preview "$out/app-today-full.png" --app today --size 1920x1080 --skin classic --theme light "${common[@]}" || echo "failed full"
for w in due countdown focus; do run --preview "$out/mini-$w.png" --widget $w --skin lyceum --theme dark "${common[@]}" || echo "failed mini $w"; done
ls "$out" | wc -l
