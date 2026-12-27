---
name: SpaceBattle Dashboard
description: Topographic drafting-sheet control panel for the distributed SpaceBattle game server and 2-node cluster.
colors:
  primary: "#cf2e22"
  primary-hover: "#b52419"
  cobalt: "#1a5c96"
  cobalt-hover: "#144a79"
  cobalt-soft: "#e8f1fa"
  shell-bg: "#18222e"
  shell-border: "#0e161f"
  shell-ink: "#f4f6f8"
  shell-muted: "#b4c0cc"
  page-bg: "#edf0ec"
  surface: "#ffffff"
  well: "#f7f9f5"
  canvas-bg: "#fbfcfa"
  ink-primary: "#161d26"
  ink-secondary: "#42505e"
  ink-muted: "#5c6b77"
  border-panel: "#cfd5ce"
  hairline: "#dce1da"
  ok: "#157347"
  warn: "#b45309"
  err: "#b91c1c"
  dark-page-bg: "#111821"
  dark-surface: "#18222e"
  dark-shell-bg: "#0b1118"
  dark-primary: "#e0463a"
  dark-cobalt: "#58a6ff"
typography:
  headline:
    fontFamily: "Golos Text, system-ui, -apple-system, BlinkMacSystemFont, Segoe UI, Roboto, sans-serif"
    fontSize: "1rem"
    fontWeight: 700
    lineHeight: 1.25
    letterSpacing: "-0.02em"
  title:
    fontFamily: "Golos Text, system-ui, -apple-system, BlinkMacSystemFont, Segoe UI, Roboto, sans-serif"
    fontSize: "0.8125rem"
    fontWeight: 600
    lineHeight: 1.35
    letterSpacing: "-0.01em"
  body:
    fontFamily: "Golos Text, system-ui, -apple-system, BlinkMacSystemFont, Segoe UI, Roboto, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 400
    lineHeight: 1.45
    letterSpacing: "0em"
  kpi:
    fontFamily: "JetBrains Mono, ui-monospace, SFMono-Regular, Menlo, Consolas, monospace"
    fontSize: "1.5rem"
    fontWeight: 600
    lineHeight: 1.2
    letterSpacing: "-0.02em"
  mono:
    fontFamily: "JetBrains Mono, ui-monospace, SFMono-Regular, Menlo, Consolas, monospace"
    fontSize: "0.75rem"
    fontWeight: 500
    lineHeight: 1.4
    letterSpacing: "0em"
rounded:
  sm: "2px"
  md: "3px"
  lg: "4px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
  xxl: "24px"
components:
  button-primary:
    backgroundColor: "{colors.primary}"
    textColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "6px 12px"
  button-primary-hover:
    backgroundColor: "{colors.primary-hover}"
    textColor: "{colors.surface}"
  button-secondary:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink-primary}"
    rounded: "{rounded.md}"
    padding: "6px 12px"
  shell-button:
    backgroundColor: "{colors.shell-bg}"
    textColor: "{colors.shell-ink}"
    rounded: "{rounded.md}"
    padding: "4px 10px"
  nav-tab:
    backgroundColor: "{colors.shell-bg}"
    textColor: "{colors.shell-muted}"
    rounded: "0px"
    padding: "0 14px"
    height: "52px"
  panel:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink-primary}"
    rounded: "{rounded.lg}"
    padding: "16px"
  turn-badge-player:
    backgroundColor: "{colors.cobalt}"
    textColor: "{colors.surface}"
    rounded: "{rounded.sm}"
    padding: "4px 10px"
---

# Design System: SpaceBattle Dashboard

## Overview

**Creative North Star: "The Topographic Control Sheet"**

The SpaceBattle Dashboard translates Swiss Federal Cartography (Swisstopo) into a calm, high-legibility operational interface for live university defenses and local cluster debugging. A committed alpine-slate top bar and matching bottom status strip frame crisp mineral-stone workplanes, keeping the 2D arena, migration controls, and telemetry readable from across a classroom projector in either light or dark theme.

**Key Characteristics:**
- Committed alpine-slate shell (`#18222e` light / `#0b1118` dark) anchoring top navigation and bottom live cluster telemetry.
- Mineral-stone ground (`#edf0ec` / `#111821`) with flat, hairline-bordered white or slate workplanes (`1px solid`, zero blur shadows).
- Strict dual-accent discipline: Swiss vermilion (`#cf2e22` / `#e0463a`) for the single primary action and combat/error signals; cobalt (`#1a5c96` / `#58a6ff`) for player fleet, fuel meter, focus, and active selection.
- Cartographic 2D Canvas featuring perimeter coordinate rulers, `20×20` sector boundaries (`S0,0`, `S1,0`), dashed midpoint lines, heading vectors, and measured label plates that never clip text.

## Colors

Restrained cartographic neutrals framed by an alpine-slate shell, with vermilion and cobalt carrying strictly defined operational roles.

### Primary
- **Swiss Vermilion** (`#cf2e22` light / `#e0463a` dark): Reserved for the brand diamond mark, the active topbar tab underline, the single filled primary CTA per view, and critical combat or error cues.

### Secondary
- **Survey Cobalt** (`#1a5c96` light / `#58a6ff` dark): Friendly player ships, selection compass rings, active turn badge, fuel bar above 50%, selected list rows, and keyboard focus rings.

### Neutral
- **Alpine Slate Shell** (`#18222e` light / `#0b1118` dark): Full-bleed `52px` top navigation bar and `34px` bottom cluster status strip.
- **Mineral Ground** (`#edf0ec` light / `#111821` dark): Outer workspace canvas behind workplane panels.
- **Drafting Sheet** (`#ffffff` light / `#18222e` dark): Primary content panels, sidebar, and KPI strip.
- **Survey Well** (`#f7f9f5` light / `#141d27` dark): Arena header bar, thread lanes, table headers, and collapsible detail panels.
- **Panel Border / Hairline** (`#cfd5ce` / `#dce1da` light; `#283748` / `#243242` dark): Structural `1px` separation replacing soft drop shadows.

### Semantic
- **Alpine Green** (`#157347` / `#4ade80`): Live online node labels in the status bar, admin role badge, and victory/success notices.
- **Survey Ochre** (`#b45309` / `#f59e0b`): Bot turn state, non-zero queue/proxy counters, and mid-level fuel (20–50%).
- **Alert Crimson** (`#b91c1c` / `#f87171`): Enemy fleet ships, destructive actions (`Снимок и стоп`, `Выстрел`), destroyed ship badges, and errors.

### Named Rules
**The Single Vermilion Voice Rule.** Each view exposes at most one filled vermilion primary button. Competing actions drop to hairline secondary or outline danger styling.

## Typography

**Display & UI Font:** `Golos Text` (system sans fallback)
**Data & Coordinate Font:** `JetBrains Mono` (system monospace fallback, `tabular-nums`)

**Character:** Compact geometric humanist sans for Russian labels paired with crisp tabular monospace strictly for coordinates, step counters, short match IDs, telemetry rates, and keycaps.

### Hierarchy
- **Headline / Brand** (`700`, `16px`, `-0.02em`): `SpaceBattle` wordmark in the topbar.
- **KPI Figure** (`600`, `24px` mono, `-0.02em`): Primary live metrics in `Метрики`.
- **Title** (`600`, `13px`, `-0.01em`): Panel and sidebar section headings.
- **Body** (`400/500`, `14px`, `1.45`): Controls, tables, notices, and instructions.
- **Mono Metadata** (`500`, `12px` mono): Step readout, sector ruler labels, thread IDs, and statusbar readouts.

### Named Rules
**The Tabular Stability Rule.** Active tabs keep `font-weight: 500` identical to inactive tabs, and every live number uses `tabular-nums` so updates never shift layout.

## Layout

Full-width dark shell bars (`max-width: 1440px` inner container, `24px` desktop horizontal padding) sandwich a single flexible workspace column (`gap: 16px`, `4px` spacing rhythm).

- **Play (`#play`):** 2-column asymmetric split (`1fr` topographic arena sheet + `336px` unified right control sidebar), fitting above the fold at `1440×900`.
- **Matches (`#matches`):** `280px` match roster + `1fr` live spectator sheet and ships table.
- **Replays (`#replays`):** `260–320px` source/branch column + `1fr` replay canvas, timeline bar, and command log.
- **Cluster (`#cluster`):** 2-column node cards (`node-1` and `node-2`) with thread lanes and shortened match IDs so action buttons never clip horizontally.
- **Metrics (`#metrics`):** 4-column primary KPI strip, compact secondary inline row, and balanced 3-column SVG chart grid.
- **Responsive:** At `max-width: 960px`, topbar wraps cleanly with a scrollable tab strip, 2/3-column layouts collapse to `1fr`, KPI strip folds to `2×2`, and canvas height steps from `520px` to `360px` (`300px` below `520px`).

## Elevation & Depth

**Flat structural hierarchy.** The interface uses zero blurred drop shadows. Depth is conveyed exclusively through tonal shifts (`page-bg` → `surface` → `well`), `1px` borders, and high-contrast shell framing.

### Named Rules
**The Flat Hairline Rule.** Panels sit flush on the mineral ground with `1px solid` borders. Inner sub-panels (`arena-sheet`, `thread-lane`, `details-panel`) omit duplicate outer borders when nested.

## Shapes

Sharp, technical cartographic radii (`2px` for badges/keycaps/tags, `3px` for buttons/inputs/segmented controls, `4px` for outer panels and arena sheets). Topbar navigation tabs use square bottom edges (`0px` radius) with a `2px` bottom indicator line.

## Components

### Buttons
- **Primary:** Vermilion fill (`#cf2e22`), white text, `1px` darker edge, `3px` radius, `6px 12px` padding. Hover shifts to `#b52419`.
- **Secondary:** White surface, `#c5ccc4` border, `#161d26` text, `150ms ease-out` hover tint.
- **Danger:** Soft vermilion tint (`#fcf4f4`), `#dfb4b1` border, `#b91c1c` text.
- **Shell Button:** Transparent inside alpine-slate bar, `#354557` border, crisp light ink.

### Navigation Tabs
- **Style:** Inline inside the `52px` alpine-slate topbar, `52px` height, `0 14px` padding, `2px` vermilion bottom rule when selected. Hover and focus keep `background: transparent` for uninterrupted contrast.

### Segmented Scenario Control
- **Style:** `#edf0ec` recessed track with `1px` border and wrapping enabled on narrow viewports; active button switches to solid `#ffffff` with hairline stroke.

### Topographic Arena Sheet (`SpaceCanvas`)
- **Structure:** Single `.arena-sheet` card combining `.arena-sheet-head` (slot for turn badge, step readout, zoom controls) directly above the `canvas-shell`.
- **Canvas Grammar:** Minor `1×1` grid, `20×20` sector boundaries, dashed midpoint contours, `S0,0` sector tags, pinned top/left perimeter coordinate rulers, vector heading ticks, dashed cobalt selection ring, and dynamically measured label plates.

### Key-Value Grid & KPI Strip
- **Style:** Hairline-divided 2-column `.kv-grid` for ship telemetry (`Боезапас`, `Угол`, `Позиция`) and 4-column `.kpi-strip` separating primary live rates from secondary cumulative counters.

### Exception Badges
- **Rule:** Badges mark exceptions or active states only (`Администратор`, `Уничтожен`, `Офлайн`, `Приём на паузе`, non-zero queues/proxies, match winners). Default metadata renders as plain text.

## Do's and Don'ts

### Do:
- **Do** keep one filled vermilion `primary` button per visible tab view.
- **Do** use `Golos Text` for UI copy and `JetBrains Mono` (`tabular-nums`) for coordinates, IDs, and live counts.
- **Do** preserve light and dark parity across both CSS tokens and Canvas rendering colors.
- **Do** draw metric charts with straight polylines, hairline baselines/max lines, and square data point markers.

### Don't:
- **Don't** add glowing borders, gradient fills, pulsing dots, or blurred drop shadows.
- **Don't** chain unrelated metadata with `·` or `|` separators, or add zero-padded decorative numbering (`01`, `02`, `03`).
- **Don't** let global button hover rules paint a light background behind white topbar tab labels.
- **Don't** print raw 32-character hex GUIDs in tables or winner banners; resolve usernames or shorten with an ellipsis and full `title` tooltip.
