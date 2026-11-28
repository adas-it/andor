# DESIGN.md — AdasIT Andor

> **Status:** v0.2 (draft for review). **Owner:** Andor POC team. **Last updated:** 2026-05.
> **Scope:** Visual design system and UI guidelines for the web-based **Andor**.
> **Audience:** designers, front-end/back-end developers, reviewers, **and AI coding agents**.
> **Machine-readable tokens:** [`tokens/tokens.css`](tokens/tokens.css) (Tailwind v4 / shadcn) · [`tokens/tokens.json`](tokens/tokens.json) (W3C DTCG).

---

## Table of contents

0. [How to use this document](#0-how-to-use-this-document)
1. [Hard rules (TL;DR)](#1-hard-rules-tldr)
2. [Sources and precedence](#2-sources-and-precedence)
3. [Brand foundations](#3-brand-foundations)
4. [Color](#4-color)
5. [Typography](#5-typography)
6. [Layout, spacing and the application shell](#6-layout-spacing-and-the-application-shell)
7. [Shape, borders and elevation](#7-shape-borders-and-elevation)
8. [Gradients](#8-gradients)
9. [Iconography](#9-iconography)
10. [Motion](#10-motion)
11. [Components](#11-components)
12. [Shell patterns](#12-shell-patterns)
13. [Interaction patterns](#13-interaction-patterns)
14. [Sign-in and authentication screens](#14-sign-in-and-authentication-screens)
15. [Content, voice and terminology](#15-content-voice-and-terminology)
16. [Accessibility](#16-accessibility)
17. [Internationalization](#17-internationalization)
18. [Data visualization](#18-data-visualization)
19. [Implementation guide](#19-implementation-guide)
20. [Mockups: what to keep, what to change](#20-mockups-what-to-keep-what-to-change)
21. [Decision log](#21-decision-log)
22. [Open questions](#22-open-questions)
23. [Changelog](#23-changelog)

---

## 0. How to use this document

- **Normative language.** **MUST** / **MUST NOT** are hard requirements; reviews reject violations. **SHOULD** / **SHOULD NOT** are strong defaults; deviations need a reason in the PR. **MAY** is optional.
- **Token first.** Every color, size, radius, shadow, duration and font in the UI comes from a token in [`tokens/tokens.css`](tokens/tokens.css). If a value you need does not exist, propose a token here first. Do not hard-code it.
- **Component first.** Build screens from the shadcn/ui-based components in §11. Do not hand-roll a component that already exists.
- **When in doubt.** Follow the precedence in §2. If it is still unclear, add an item to §22 *Open questions* and pick the most conservative option: less color, less decoration, more consistency.
- **For AI agents.** Read §1, §2, §4.4, §5.3, §11 and §20 before generating UI code. Never copy CSS from the mockups (§20). They are reference material only.

---

## 1. Hard rules (TL;DR)

| # | Rule |
|---|------|
| R1 | **AdasIT branding.** The product is **Andor** by **AdasIT**. Use only the white AdasIT logo (`adasit-logo.svg`) on the ink topbar and sign-in header (§3.2). |
| R2 | **Deep Purple `#4F2C80` is for the accent bar end and dark surfaces.** Errors and destructive actions use the functional red `--destructive` `#DC2626` (§4.4). |
| R3 | **Default primary action = AdasIT Purple** (`bg-primary`). **Brand CTA** (`bg-brand`) is reserved for *Sign in* and *Save* (§11.1). |
| R4 | **Fonts.** Inter for all UI text. Space Mono (uppercase, tracked) for display text only: page titles, eyebrows, KPI values, sidebar group labels (§5). No other brand fonts or system fonts. Fonts MUST be self-hosted. |
| R5 | **Icons:** Lucide only (`LucideIcon` from `BlazorBlueprint.Icons.Lucide`), 1.75 px stroke, 16 / 20 / 24 px (§9). No hand-drawn SVGs or emoji. |
| R6 | **Semantic tokens only** in components (`bg-card`, `text-muted-foreground`, `border-input`, `bg-success-soft`…). No hex values, no `rgb()`, no Tailwind palette colors (`bg-red-500`, `text-gray-600`) in application code. |
| R7 | **Gradients are code, not images**, and only in the places listed in §8. |
| R8 | **Color is never the only signal.** Status always pairs color with text and/or an icon (§16). |
| R9 | **Contrast:** WCAG 2.2 AA minimum. Text ≥ 4.5:1, large text and UI boundaries ≥ 3:1, visible focus on every interactive element (§16). |
| R10 | **No hard-coded UI strings.** All copy lives in i18n resources (English source). Uppercase is applied with CSS (`.type-display`, `.type-eyebrow`, `.type-caps`), never typed in caps (§15, §17). |
| R11 | **Secrets are write-only.** Passwords, client secrets and bind credentials are never displayed or returned after saving (§13.5). |
| R12 | **Destructive actions need confirmation** with an `AlertDialog` that names the object and its consequences (§13.4). |
| R13 | **Light theme is the default.** The sidebar is always dark (`--gradient-sidebar`, Ink to Deep Purple). A dark theme is provisional (§4.7). |
| R14 | **One look for everything.** Same page header, same table, same dialog footer, same status badges on every screen. Consistency wins over local optimization. |

---

﻿## 2. Sources and precedence

### 2.1 Precedence (highest first)

1. **The AdasIT palette** (§4.1): primary `#6639A6`, light `#9B75D0`, mid `#7F4FC3`, dark `#4F2C80`, neutral `#E6E6E6` and white.
2. **This document's derived decisions** (§21): neutral scales, functional status colors, density and component specs.
3. **Mockups and prototypes**: information architecture, flows, screen inventory, copy and behavior only. Any visual conflict is resolved against them (§20).

> If two sources conflict, the higher one wins. Record the conflict and its resolution in §21.

### 2.2 Reference material in this repo

| What | Path |
|---|---|
| Logo assets | [`assets/logo/`](assets/logo/) |
| Design tokens | [`tokens/`](tokens/) |

### 2.3 Key branding rules for software

- The GUI shows the white **AdasIT logo** (`adasit-logo.svg`) on the ink topbar and sign-in header.
- Use **AdasIT brand colors** for screens and buttons.
- Gradients are **built in code**, not embedded as images.
- Andor is a web product and uses Inter, Space Mono and Lucide.
- Copyright string: **`©AdasIT all rights reserved`**.
- In copy, refer to the company as **AdasIT** or "we/our", and to the product as **Andor**.

---

## 3. Brand foundations

### 3.1 Personality

AdasIT positions itself as precise, trustworthy and technical, with a calm confidence. For an administration tool this means:

- **Calm.** Mostly neutral surfaces. Color carries meaning: action, status, selection.
- **Precise.** A clear grid, aligned numbers, exact terminology, no decorative noise.
- **Trustworthy.** Predictable patterns, explicit confirmations, visible system state (pending changes, health, audit).
- **Distinctive in small doses.** The purple chrome, the accent gradient and the Space Mono display type give brand character. They are used sparingly.

### 3.2 Logo

| Rule | Spec |
|---|---|
| Allowed variant | The **white (reversed)** AdasIT logo, `assets/logo/adasit-logo.svg`, for dark or purple surfaces. |
| Surfaces | Only on the ink topbar (`bg-topbar`), the sign-in and MFA headers and other dark/purple surfaces. Never on white. |
| Clear space | At least the **height of the letter "A"** on all sides. Nothing intrudes: no text, borders or the accent bar. |
| Minimum size (screen) | Height **≥ 24 px**. Default in the topbar: **38 px**. Sign-in header: **48 px**. |
| Don'ts | Do not recolor, stretch, rotate, outline, add effects or shadows, animate, or place it on busy imagery. Do not rebuild the logo with a font. |

### 3.3 Logo placement

- Placement: **top-left of the topbar** (§6.3) and **top-left of the sign-in header** (§14).
- Give the image `alt="AdasIT Andor"`.

### 3.4 Product naming

- The product is **Andor**; the company is **AdasIT**.
- Shell product label: **"Configuration"**, shown next to the logo and separated by a 1 px vertical divider. Keep it in a single i18n key, `app.productName`.
- Copyright appears in the sign-in footer and in *About* (user menu): `©AdasIT all rights reserved` plus the version and build.

---

## 4. Color

### 4.1 Brand palette (authoritative)

| Token | Name | Hex | Role in this app |
|---|---|---|---|
| `--andor-ink` | **Ink** | `#1F1530` | Main text |
| `--andor-white` | **White** | `#FFFFFF` | Cards, dialogs, text on purple |
| `--andor-purple` | **AdasIT Purple** | `#6639A6` | Topbar, primary and brand actions, links, focus ring, selection |
| `--andor-purple-light` | **Light Purple** | `#9B75D0` | Accents on dark surfaces, gradient stops |
| `--andor-purple-mid` | **Mid Purple** | `#7F4FC3` | Hover and secondary accents |
| `--andor-purple-deep` | **Deep Purple** | `#3B2266` | Bottom stop of the sidebar gradient only |
| `--andor-purple-dark` | **Dark Purple** | `#4F2C80` | Hover states, accent bar end |
| `--andor-neutral` | **Neutral** | `#E6E6E6` | Dividers, sidebar text, chart "other" |
| `--andor-slate` | **Slate** | `#57576E` | Secondary text, icons, chart series |
| `--andor-info` | **Info Blue** | `#1D4ED8` | Info status, chart series |

### 4.2 Proportions

Aim for roughly **70% neutral surfaces** (white and off-white), **20% purple chrome** (topbar, sidebar, primary buttons), **≤ 8% purple accents** (CTA, links, selection, focus) and **≤ 2% other accents** (gradient, info blue).

### 4.3 Derived scales

These are derived from the brand palette. They are needed for UI states the palette does not define.

**Neutrals.** Ink-tinted for text and lines, warm for surfaces.

| Step | Hex | Use |
|---|---|---|
| 0 | `#FFFFFF` | Card, popover, dialog, topbar, input background |
| 25 | `#FAFAF8` | Subtle zebra / nested surface |
| 50 | `#F6F4F9` | **App canvas** (`--background`) |
| 75 | `#F3F2EE` | Muted surface, secondary button, table header background |
| 100 | `#E9E9EE` | Neutral badge background, skeleton |
| 200 | `#E5E4EA` | **Borders and dividers** (decorative) |
| 300 | `#C4C3CF` | Disabled borders, track of progress/slider |
| 400 | `#8C8BA0` | **Input borders** (≥ 3:1 on white), placeholder icons |
| 500 | `#6B6B80` | **Muted text** (5.2:1 on white) |
| 600 | `#57576E` | Slate: secondary text, icons |
| 700 | `#403F57` | Strong secondary |
| 800 | `#312F4B` | Sidebar hover, dark muted |
| 900 | `#1F1530` | Ink: text, primary |
| 950 | `#1B1A32` | Deep dark (dark theme canvas) |

**AdasIT Purple:** 50 `#F3EDFA` · 100 `#E6DCF3` · 300 `#9B75D0` · **500 `#6639A6`** · 600 `#4F2C80` (hover) · 700 `#4F2C80` (text on purple-50).
**Info Blue:** 50 `#E8EFFD` · **500 `#1D4ED8`** · 600 `#1E40AF`.

### 4.4 Semantic tokens (light theme)

Components MUST use these names. They follow shadcn/ui conventions plus AdasIT additions (`brand`, `link`, `success`, `warning`, `info`, `*-soft`).

| Token | Value | Use |
|---|---|---|
| `background` / `foreground` | `#F6F4F9` / `#1F1530` | App canvas and default text |
| `card` / `popover` | `#FFFFFF` | Cards, menus, dialogs |
| `primary` / `-foreground` / `-hover` | `#6639A6` / `#FFF` / `#4F2C80` | **Default** action button, checked switch/checkbox, selected calendar day |
| `brand` / `-foreground` / `-hover` | `#6639A6` / `#FFF` / `#4F2C80` | **Brand CTA**: *Sign in*, *Save* |
| `brand-soft` / `-foreground` | `#F3EDFA` / `#4F2C80` | Selected row, active tab underline background, "current" highlights |
| `secondary` / `muted` | `#F3F2EE` | Secondary button, muted panels |
| `muted-foreground` | `#6B6B80` | Descriptions, helper text, table metadata |
| `accent` / `-foreground` | `#F3EDFA` / `#4F2C80` | Hover/focus background of ghost buttons, menu items, list rows |
| `link` / `link-hover` | `#6639A6` / `#4F2C80` | Text links (underline on hover/focus) |
| `destructive` / `-hover` | `#DC2626` / `#B91C1C` | Destructive buttons, error borders |
| `danger-text` | `#B91C1C` | Error messages, invalid field text |
| `danger-soft` / `-foreground` | `#FEE2E2` / `#991B1B` | Error badges, error alert background |
| `success` / `success-soft` / `-foreground` | `#15803D` / `#DCFCE7` / `#166534` | OK, online, active, completed |
| `warning` / `warning-foreground` | `#F59E0B` / `#1F1530` | Warning fills (bars, dots, icon tiles). **Text on warning is Ink** |
| `warning-text` | `#B45309` | Warning text on white |
| `warning-soft` / `-foreground` | `#FEF3C7` / `#92400E` | Warning badges, alert background |
| `info` / `info-soft` / `-foreground` | `#1D4ED8` / `#E8EFFD` / `#1E40AF` | Informational status, "in progress" |
| `neutral-soft` / `-foreground` | `#E9E9EE` / `#57576E` | Neutral badges: disabled, unknown, not configured |
| `border` | `#E5E4EA` | Card borders, dividers, table row lines |
| `input` | `#8C8BA0` | Borders of inputs, selects, checkboxes, radios |
| `ring` | `#6639A6` | Focus ring on light surfaces |
| `sidebar` / `sidebar-foreground` | `#1F1530` (solid fallback) / `#F2F2F2` | Navigation background and item text |
| `sidebar-background` | `--gradient-sidebar` (light) / solid `sidebar` (dark) | Background image painted over `bg-sidebar` |
| `sidebar-muted-foreground` | `#CDBBE9` | Sidebar group labels, secondary sidebar text |
| `sidebar-primary` | violet 35% on Ink | Active nav item background |
| `sidebar-indicator` | `#E6E6E6` | 3 px inset bar on the active nav item |
| `sidebar-accent` | white 10% | Nav item hover |
| `sidebar-ring` | `#E6E6E6` | Focus ring inside the sidebar (and any dark surface) |
| `overlay` | Ink 950 @ 55% | Dialog and sheet backdrop |

> **Why not purple for errors?** Errors must not read as brand. `#DC2626` is the functional red used for destructive actions and errors.

### 4.5 Status mapping (single source for every screen)

| Meaning | Token family | Examples |
|---|---|---|
| Positive / healthy | `success` | Online, Active, Enabled, Connected, Success, Completed step |
| Needs attention | `warning` | Degraded, Partially configured, Locked, Storage ≥ 80%, Pending changes |
| Error / failure / critical | `danger` (`destructive`) | Offline, Failed, Critical alarm, Storage ≥ 95%, Connection test failed |
| Informational / in progress | `info` | Info alarm, Must change password, Running, Syncing |
| Neutral / inactive | `neutral` | Disabled, Not configured, Unknown, Never, Draft |
| Brand highlight (not status) | `brand-soft` | Selected, Current step, Default item |

**Domain mappings**

| Domain | Value → token |
|---|---|
| User status | Active → success · Must change password → info · Locked → warning · Disabled → neutral |
| User source | Local / Identity provider → **neutral outline** badge with icon (a source is not a status) |
| Device state | Online → success · Degraded/Warning → warning · Offline → danger · Unknown/Disabled → neutral |
| Alarm priority | Critical → `destructive` solid · High → danger-soft · Medium → warning-soft · Low → neutral-soft · Info → info-soft |
| Audit result | Success → success · Warning → warning · Failed → danger |
| Identity provider | Enabled → success · Disabled → neutral · Connection error → danger |

### 4.6 Chart palette

Categorical series, in order: `chart-1` AdasIT Purple → `chart-2` Info Blue → `chart-3` Slate → `chart-4` Light Purple → `chart-5` Light Purple → `chart-6` Neutral (use for "Other").

- Light Purple and Neutral are below 3:1 on white. When used, separate slices or bars with a **1 px white/card gap**, and always show values or labels. Never encode critical information with these two alone.
- **Status charts** (health donut, storage meters) use the status tokens (§4.5), not the categorical palette.
- Deep Purple MUST NOT be a chart color,.

### 4.7 Dark theme (provisional)

A `.dark` token set exists in `tokens.css` so components are built theme-ready. It is **not in POC scope** and has not been validated. Do not ship a theme switch until Q5 is decided and contrast has been verified screen by screen. The **sidebar is dark in both themes**.

### 4.8 Contrast reference (measured)

| Foreground on background | Ratio | Result |
|---|---|---|
| Ink `#1F1530` on white | 17.4 | AAA |
| Ink on canvas `#F6F4F9` | 15.9 | AAA |
| White on AdasIT Purple `#6639A6` (buttons) | 7.8 | AAA |
| AdasIT Purple text/link on white | 7.8 | AAA |
| Slate `#57576E` on white | 7.0 | AAA |
| Muted `#6B6B80` on white / on muted `#F3F2EE` | 5.2 / 4.6 | AA |
| Input border `#8C8BA0` on white / on canvas `#F6F4F9` | 3.3 / 3.1 | AA (non-text) |
| Input border `#8C8BA0` on muted `#F3F2EE` | 3.0 | ✗ borderline — inputs always sit on `card`/`background` (white), never on `muted` |
| White on destructive `#DC2626` | 4.8 | AA |
| `#B91C1C` on `#FEE2E2` (danger badge) | 5.3 | AA |
| `#166534` on `#DCFCE7` (success badge) | 6.5 | AA |
| `#92400E` on `#FEF3C7` (warning badge) | 6.4 | AA |
| `#1E40AF` on `#E8EFFD` (info badge) | 10.3 | AAA |
| `#4F2C80` on `#F3EDFA` (brand-soft) | 9.1 | AAA |
| Ink on warning `#F59E0B` | 7.3 | AAA |
| White on warning `#F59E0B` | 2.2 | ✗ **never** |
| Sidebar text `#F2F2F2` on Deep Purple `#3B2266` (gradient end, worst case) | 11.7 | AAA |
| Sidebar label `#CDBBE9` on Deep Purple `#3B2266` (worst case) | 7.4 | AAA |
| Sidebar label `#CDBBE9` on Ink `#1F1530` (gradient start) | 9.8 | AAA |
| White on Dark Purple | 10.5 | AAA |
| Light Purple `#9B75D0` on Dark Purple | 2.9 | ✗ decorative only, never text, icons or focus rings |
| Light Purple on white | 2.9 | ✗ **never as text or icon on light** |

---

## 5. Typography

### 5.1 Families

| Role | Family | Source | Why |
|---|---|---|---|
| **UI / body** (`font-sans`) | **Inter** (400, 500, 600, 700) | `@fontsource-variable/inter` | Excellent at small sizes and has tabular numbers. |
| **Display** (`font-display`) | **Space Mono** (400, 700) | `@fontsource/space-mono` | Display font: uppercase with wide tracking. This is the brand's typographic signature. |
| **Code / identifiers** (`font-mono`) | **Space Mono** 400 | same | GUIDs, URIs, IP addresses, certificate thumbprints. Keeps the family count at two. |

- Fonts MUST be **self-hosted** (bundled with the app). Installations are on-premises and often have no internet access, so Google Fonts or other CDNs MUST NOT be used.
- Fallbacks: `"Segoe UI", system-ui, sans-serif` for sans; `ui-monospace, "Cascadia Mono", Consolas, monospace` for mono.
- Not used: Barlow Condensed (mockups), Geist, Nunito Sans.

### 5.2 Display style

The display style is Space Mono, **weight 700, uppercase via CSS, letter-spacing 0.08em** (eyebrows 0.12em), line-height 1.2. Use the classes `.type-display` and `.type-eyebrow`.

Use display type **only** for:

- the page title (H1),
- eyebrows (small labels above headlines),
- sidebar group labels,
- KPI values and other big numbers,
- the sign-in hero headline and form title.

**Never** use display type for body text, buttons, form labels, table cells, menus, card titles or anything longer than about 40 characters.

### 5.3 App type scale

Dense, desktop-first admin scale. The default UI size is **14 px** (`text-sm`). Marketing sizes (h0 120 px, h1 84 px…) MUST NOT be used.

| Style | Family / weight | Size / line | Case & tracking | Use |
|---|---|---|---|---|
| `display-xl` | Space Mono 700 | 36 / 44 | UPPER, 0.08em | Sign-in hero headline |
| `page-title` (H1) | Space Mono 700 | 24 / 32 | UPPER, 0.08em | One per page |
| `kpi-value` | Space Mono 700 | 28 / 36, `tabular-nums` | — | KPI cards, big counters |
| `eyebrow` | Space Mono 700 | 11 / 16 | UPPER, 0.12em | Above headlines, sidebar group labels |
| `section-title` (H2) | Inter 600 | 18 / 28 | Sentence | Section inside a page |
| `card-title` (H3) | Inter 600 | 16 / 24 | Sentence | Card and dialog titles |
| `body` | Inter 400 | 14 / 20 | Sentence | Default text, table cells, inputs |
| `body-strong` | Inter 600 | 14 / 20 | — | Primary cell (name), emphasis |
| `body-lg` | Inter 400 | 16 / 24 | — | Page description, sign-in body, empty states |
| `label` | Inter 500 | 14 / 20 | Sentence | Form labels, buttons |
| `caption` | Inter 400 | 12 / 16 | — | Helper text, metadata, timestamps |
| `caps` | Inter 600 | 12 / 16 | UPPER, 0.04em | Table headers, KPI labels |
| `badge` | Inter 600 | 12 / 16 | Sentence | Badges and pills |
| `code` | Space Mono 400 | 13 / 20 | — | Identifiers, URIs, JSON |

Implementation (Tailwind classes):

| Style | Classes |
|---|---|
| `display-xl` | `type-display text-4xl` |
| `page-title` | `type-display text-2xl` |
| `kpi-value` | `font-display font-bold text-3xl tabular-nums` |
| `eyebrow` | `type-eyebrow` (11 px built in) |
| `section-title` | `text-lg font-semibold` |
| `card-title` | `text-base font-semibold` |
| `body` / `body-strong` | `text-sm` / `text-sm font-semibold` |
| `body-lg` | `text-base` |
| `label` | `text-sm font-medium` |
| `caption` | `text-xs text-muted-foreground` |
| `caps` | `type-caps` |
| `badge` | `text-xs font-semibold` |
| `code` | `font-mono text-[13px]/5` |

Rules:

- Maximum line length for prose is **72ch**. Descriptions under page titles use `max-w-[72ch]`.
- Numbers in tables, KPIs and meters use `tabular-nums`. Right-align numeric columns.
- Weights: 400, 500, 600 and 700 only. No italics in UI; use them only for quotes in documentation.
- Truncate with an ellipsis plus a tooltip that shows the full value. Never truncate the primary identifier of a row without a tooltip.

---

## 6. Layout, spacing and the application shell

### 6.1 Spacing

- **4 px base grid.** Use only Tailwind spacing steps: 1 (4), 2 (8), 3 (12), 4 (16), 5 (20), 6 (24), 8 (32), 10 (40), 12 (48), 16 (64).
- Inside a component: 4–12 px. Between related elements: 16 px. Between groups or cards: **24 px**. Between page sections: 32 px.
- Card padding is **20 px** (`p-5`). Card header is `px-5 py-4` with a bottom border.
- Content padding is **24 px** (`p-6`); **32 px** at ≥ 1536 px.

### 6.2 Shell structure

```
┌───────────────────────────────────────────────────────────────────────────────┐
│ TOPBAR 56px  [logo │ Configuration]  [☰] [ Search… Ctrl+K ]   [pending changes: Undo Save]  [health] [🔔] [🌐] [avatar] │
├═══════════════════════════════ accent bar 2px ════════════════════════════════┤
│ SIDEBAR 256px   │ CONTENT (canvas #F6F4F9, scrolls)                            │
│ (Ink)   │  Breadcrumb (depth ≥ 2)                                       │
│  OVERVIEW       │  PAGE TITLE ................................ [Secondary] [Primary] │
│   Dashboard     │  Description (muted, max 72ch)                                │
│  CONFIGURATION  │  [ KPI ][ KPI ][ KPI ][ KPI ]          (optional)             │
│   ① Devices     │  ┌ Card ──────────────────────────────────────────────┐      │
│   …             │  │ toolbar: search · filters ·            · export      │      │
│  IDENTITY       │  │ table / form / tree                                  │      │
│   Users …       │  └──────────────────────────────────────────────────────┘      │
│  SYSTEM         │                                                               │
│ ─────────────── │                                                               │
│ Setup 71% ▓▓▓░  │                                                               │
└─────────────────┴───────────────────────────────────────────────────────────────┘
```

| Region | Spec |
|---|---|
| Topbar | Height **56 px**, `bg-topbar` (ink `#1F1530`), full width, fixed. Logo left inside a 256 px zone that aligns with the sidebar. 1 px `border` bottom, then the **2 px accent bar** (§8) across the full width. |
| Sidebar | Width **256 px**; collapsed rail **64 px** (icons + tooltips). `bg-sidebar bg-(image:--sidebar-background)`: a vertical `--gradient-sidebar` that starts at ink, so it joins the topbar with no seam, and ends at Deep Purple. Scrolls independently. |
| Content | Fluid width. Scrolls independently. Forms and settings max width **960 px**; tables use full width. |
| z-index | content 0 · sticky table header 10 · sidebar 30 · topbar 40 · popover/menu 50 · dialog/sheet 60 · toast 70 · tooltip 80 |

### 6.3 Page header (every page)

1. **Breadcrumb**: only when the page is at depth ≥ 2 (for example *Users › j.silva*). Left-aligned above the title, `caption`, muted, `›` separators.
2. **Title row**: H1 `page-title` on the left (optionally followed by a status badge). Page-level actions on the right: secondary actions first, then **at most one primary** action on the far right (for example *Add user*).
3. **Description**: `body-lg`, muted, max 72ch, 4 px under the title. Optional, but recommended on configuration pages; explain *what this page controls*.
4. 24 px gap, then content.

### 6.4 Page templates

| Template | Composition | Examples |
|---|---|---|
| **Dashboard** | KPIs (≤ 4 per row) → 2-column grid of cards (8/4 split at ≥ 1280) | Dashboard |
| **List** | Header → optional KPIs → card containing toolbar (search, filters, primary *Add*) + data table → footnote | Users, Identity providers, Audit, Client applications |
| **Ordered list** | Header → policy controls in the card toolbar → reorderable table | Group mapping |
| **Detail / Edit** | Header with breadcrumb + status → tabs (optional) → form sections in cards → sticky action bar when dirty | Identity provider, User group |
| **Master–detail** | Tree or list (320–400 px, resizable) + detail pane | Users |
| **Grid editor** | Toolbar + full-bleed editor (scrolls in both directions) | Schedules |
| **Wizard** | Stepper on top → one step per view → footer *Back / Next / Finish* | First-time setup, Add identity provider (optional) |

### 6.5 Responsive behavior

Andor is a desktop administration tool. Design for **1440 × 900** and support down to **1280 × 720** without loss. At 1024 px it must remain fully usable, with reduced comfort.

| Width | Behavior |
|---|---|
| ≥ 1536 (`2xl`) | Content padding 32 px; dashboard grid can show 3 columns. |
| 1280–1535 (`xl`) | Reference layout. |
| 1024–1279 (`lg`) | Sidebar collapses to the 64 px rail by default. Topbar hides text labels ("System healthy" → dot + tooltip). |
| 768–1023 (`md`) | Sidebar becomes an off-canvas `Sheet`. Tables scroll horizontally with a sticky first column. Dialogs are at most 90 vw. |
| < 768 | Best effort, read-only use. No layout is designed specifically for phones. |

At **200% browser zoom** every function MUST remain usable (§16).

---

## 7. Shape, borders and elevation

### 7.1 Radius

Base `--radius: 0.625rem` (10 px).

| Token | px | Use |
|---|---|---|
| `rounded-sm` | 6 | Checkbox, small chips, keyboard hints, tooltip |
| `rounded-md` | 8 | **Buttons, inputs, selects**, menu items, tabs, code blocks |
| `rounded-lg` | 10 | Popovers, menus, toasts, alerts |
| `rounded-xl` | 14 | **Cards**, KPI cards, icon tiles (12 px for tiles ≤ 40 px) |
| `rounded-2xl` | 18 | **Dialogs**, sheets (outer corner) |
| `rounded-3xl` | 22 | Sign-in card |
| `rounded-full` | — | Badges, pills, avatars, status dots, switch |

### 7.2 Borders

- Cards: `1px solid var(--border)` **plus** `shadow-card`. Do not use a heavy shadow without a border.
- Inputs: `1px solid var(--input)`; focus = ring (§16.3). Invalid = `border-destructive`.
- Tables: horizontal row lines only (`border-b border-border`). No vertical grid lines, except in the schedule grid.
- Dividers: `border-border`, 1 px. In the sidebar use `sidebar-border`.

### 7.3 Elevation

| Level | Token | Use |
|---|---|---|
| 0 | none | Canvas, flat sections, table rows |
| 1 | `shadow-xs` | Inputs, outline/secondary buttons |
| 2 | `shadow-card` | Cards, KPI cards (resting) |
| 2h | `shadow-card-hover` | **Interactive** cards on hover only (with a `-1px` translate at most) |
| 3 | `shadow-popover` | Dropdowns, popovers, combobox lists, toasts |
| 4 | `shadow-dialog` | Dialogs and sheets, over `bg-overlay` |
| — | `shadow-login` | Sign-in card only |

---

## 8. Gradients

Gradients are part of the AdasIT identity. They MUST be implemented in CSS (tokens below), never as bitmap images, and MUST appear only where listed.

| Token | Definition | Allowed in | Not allowed |
|---|---|---|---|
| `--gradient-accent-bar` | `90deg: #9B75D0 0% → #6639A6 50% → #4F2C80 100%` | **2 px bar under the topbar** (full width); 4 px top edge of the sign-in card; top edge of the *About* dialog | Buttons, text, borders of cards, progress bars, more than once per viewport |
| `--gradient-spectral-line` | `90deg: #9B75D0 0% → #6639A6 15% → #FFF 45% → #FFF 55% → #6639A6 85% → #9B75D0 100%` | 1 px dividers **on dark surfaces** (sign-in hero, dark footer) | Light surfaces (the white centre disappears) |
| `--gradient-hero` | `135deg: #1F1530 0% → #1F1530 30% → #6639A6 100%` | Sign-in hero panel, empty-state hero banner (first run), *About* header | Page backgrounds, cards, sidebar |
| `--gradient-sidebar` | `180deg: #1F1530 0% → #3B2266 100%` (`--andor-ink` → `--andor-purple-deep`) | Admin.Web sidebar (light theme, via `--sidebar-background`) | Anything else |
| `--gradient-stat` | `90deg: #9B75D0 → #9B75D0` (text via `bg-clip-text`) | Big numbers **on dark** surfaces (sign-in hero, About) | Light surfaces, body text |

Other purple gradients (e.g. `#1F1530 → #6639A6 → #E6E6E6`) MAY be used for future illustrations and marketing-like empty states, after design review.

Text on a gradient MUST sit over the dark part of the gradient. Check contrast at the lightest point behind the text.

---

## 9. Iconography

- Library: **Lucide** (`BlazorBlueprint.Icons.Lucide`, `<LucideIcon Name="…" />`). This is the same set as shadcn/ui.
- Sizes: **16 px** inline, in buttons, badges, table cells and inputs · **20 px** in navigation, topbar and card headers · **24 px** in empty states and KPI tiles. Stroke **1.75** (set globally). Icons use `currentColor`.
- An icon next to a label is decorative (`aria-hidden="true"`). An icon-only button MUST have an `aria-label` **and** a tooltip.
- Icon + text spacing: 8 px (6 px inside badges).
- Do not mix icon libraries, draw custom SVGs, or use emoji or Unicode symbols (✓, ★) as icons.

### 9.1 Domain icon map

Use these consistently everywhere (navigation, tables, search results, audit). Verify names at lucide.dev when implementing.

| Concept | Lucide icon |
|---|---|
| Dashboard | `layout-dashboard` |
| Devices / device tree | `server` (group: `folder-tree`) |
| Camera | `cctv` |
| Encoder / decoder | `cpu` / `monitor-play` |
| Recording / storage (VRM, iSCSI) | `hard-drive` |
| Workstation (Operator Client) | `monitor` |
| Schedules | `calendar-clock` |
| Events | `zap` |
| Alarms | `siren` (notifications bell: `bell`) |
| User groups | `users` |
| User | `user` |
| Identity providers | `id-card` |
| Group mapping | `link` |
| Client applications (OAuth/OIDC) | `key-round` |
| Audit | `scroll-text` |
| Pending changes | `circle-dot` |
| Save | `save` *(icon optional; label mandatory)* |
| System health | `activity` |
| Language | `languages` |
| Search | `search` |
| Status: success / warning / error / info | `circle-check` / `triangle-alert` / `circle-x` / `info` |
| Source: Local / IdP | `hard-drive` / `book-user` / `id-card` |
| More actions | `ellipsis` |
| Reorder | `grip-vertical`, `chevron-up`, `chevron-down` |
| Copy | `copy` (→ `check` for 2 s after copying) |
| External link | `external-link` |

---

## 10. Motion

| Token (Tailwind classes) | Value | Use |
|---|---|---|
| `--duration-fast` + `--easing-standard` (`duration-(--duration-fast) ease-standard`) | 150 ms, `cubic-bezier(.4,0,.2,1)` | Hover, focus, color and opacity changes, chevron rotation |
| `--duration-base` + `--easing-emphasized` (`duration-(--duration-base) ease-emphasized`) | 200 ms, `cubic-bezier(.22,1,.36,1)` | Menus, popovers, tooltips, accordion |
| `--duration-slow` + `--easing-emphasized` (`duration-(--duration-slow) ease-emphasized`) | 300 ms | Dialogs, sheets, sidebar collapse, toasts |

- Motion explains a change of state. It is never decorative. No bouncing, parallax, looping animation, or animated logos and gradients.
- Respect `prefers-reduced-motion` (handled globally in `tokens.css`).
- Skeletons may use a subtle pulse (opacity 1 → 0.6), but no shimmer gradients.
- Live data (health, alarm count) updates in place without animation. Use `aria-live="polite"` where relevant.

---

## 11. Components

Baseline: **shadcn/ui** (Radix primitives + Tailwind). In the Blazor client the components come from **BlazorBlueprint**, the Blazor port of shadcn/ui (`Tabs` → `BbTabs`, see §19). They are themed **only via tokens**. Local overrides of a component's internals require a note in this section.

Every component MUST support these states where applicable: **default, hover, focus-visible, active/pressed, disabled, loading, invalid, read-only, selected**.

### 11.1 Button

| Variant | Look | Use | Max per view |
|---|---|---|---|
| `default` (primary) | `bg-primary text-primary-foreground`, hover `bg-primary-hover` | The main action of a page, dialog or form: *Add user*, *Save* in dialogs, *Create*, *Test connection* | **1** per page header, **1** per dialog footer |
| `brand` | `bg-brand text-brand-foreground`, hover `bg-brand-hover` | **Brand CTA only:** *Sign in* (§14), *Save* (§12.2), and *Start* in the first-run wizard | 1 per screen |
| `secondary` | `bg-secondary text-secondary-foreground` | Alternative actions next to a primary | — |
| `outline` | white, `border-input`, `shadow-xs`, hover `bg-accent` | Neutral actions in toolbars: *Export CSV*, *Undo*, *Save* (topbar), *Copy* | — |
| `ghost` | transparent, hover `bg-accent text-accent-foreground` | Icon buttons, table row actions, tertiary actions, *Cancel* in a dialog | — |
| `destructive` | `bg-destructive text-destructive-foreground`, hover `bg-destructive-hover` | **Confirm** button inside a destructive `AlertDialog` only | 1 |
| `destructive-ghost` | `text-danger-text`, hover `bg-danger-soft` | *Delete* inside menus and detail pages (it opens the confirmation) | — |
| `link` | `text-link underline-offset-4 hover:underline` | Inline navigation: *View all*, *Open audit*, *Forgot password?* | — |

| Size | Height | Padding x | Text | Icon |
|---|---|---|---|---|
| `sm` | 32 px | 12 | 14/20 500 | 16 |
| `default` | **36 px** | 16 | 14/20 500 | 16 |
| `lg` | 44 px | 20 | 16/24 500 | 20 |
| `icon` | 36 × 36 (sm: 32) | — | — | 16–20 |

Rules:

- Labels are **verbs in sentence case**: *Add user*, *Save*, *Delete user*. Never *OK*, *Yes* or *Submit*.
- **Loading:** keep the width, show a spinner (`loader-circle`, rotating) in place of the leading icon, set `aria-busy`, disable the button and keep the label.
- **Disabled:** 50% opacity, `cursor-not-allowed`. If the reason is not obvious, wrap the button in a tooltip that explains why (for example "You don't have permission to delete users").
- **Order:** in dialogs and forms, *Cancel* (ghost/outline) on the left and the primary on the right, both right-aligned. In page headers the primary is right-most.

### 11.2 Text input and textarea

- Height **36 px** (sign-in: 44 px). Padding x 12. `rounded-md`, `border-input`, `bg-card`, `shadow-xs`, placeholder `text-muted-foreground`.
- **Focus:** `ring-2 ring-ring ring-offset-2 ring-offset-background`, border `ring`.
- **Invalid:** `border-destructive` + `aria-invalid="true"` + error message (§11.4).
- **Read-only:** `bg-muted`, no shadow, selectable text, plus a *Copy* button where useful.
- **Disabled:** `bg-muted`, 50% text opacity.
- Leading icon (search) 16 px at x 12, so the text starts at 36. Trailing slot for a clear (×), show/hide password, or units.
- Placeholders show **examples** (`e.g. https://idp.example.com`), never the label or instructions.
- Textarea: minimum 3 rows, vertical resize, same states.

### 11.3 Select, combobox, multi-select

- `Select` (Radix) for ≤ 10 static options. `Combobox` (`Command` in a `Popover`) for longer or searchable lists such as user groups, devices and time zones. Multi-select = combobox + chips (§11.7).
- Do not use native `<select>` in the app; mockup filters used native selects (§20).
- Trigger is styled like an input with a `chevron-down` 16 px icon. The list uses `shadow-popover`, `rounded-lg`, and item height 32 px. The selected item shows a `check` icon and is **not** colored.
- Filter selects in toolbars show the current value as the label (*All groups*, *Last 7 days*).

### 11.4 Form field anatomy

```
Label *                       (optional hint →)  [link]
[ input                                         ]
Helper text or error text (12/16)
```

- **Label** above the control: `label` style, `text-foreground`. Required fields show `*` in `text-danger-text` with `aria-hidden`, and the input has `aria-required`. (The Figma primitives specify the star in the destructive color.) If most fields are required, mark the **optional** ones instead with "(optional)".
- **Helper** text: `caption`, `text-muted-foreground`, linked via `aria-describedby`.
- **Error** text replaces the helper text: `caption`, `text-danger-text`, prefixed with a 14 px `circle-x` icon. Write **what is wrong and how to fix it** (§15.4).
- Vertical gap between fields: 16 px. Between form sections: 24 px plus a section title (`card-title`).
- Layout: a single column by default. Two columns only for short, related pairs (Host + Port, First name + Last name). Labels are never to the left of inputs, except in the compact filter toolbar ("Search for", "Provider").

### 11.5 Checkbox, radio, switch

- **Checkbox:** 16 px box, `rounded-sm`, `border-input`. Checked = `bg-primary` with a white check. Indeterminate = dash. Label on the right, 8 px gap, and the whole label is clickable.
- **Radio:** 16 px, checked = 8 px Ink inner dot. Use for 2–5 mutually exclusive options that should all be visible.
- **Switch:** 36 × 20 px. On = `bg-primary`, off = `bg-neutral-300`. Use **only for settings that take effect immediately** (or immediately become a pending change). Never use a switch inside a form that has a *Save* button; use a checkbox there.
- The hit target is ≥ 24 × 24 px, including the label.

### 11.6 Badge / status pill

- Height 20 px (`py-0.5 px-2`), `rounded-full`, `badge` text (12/16, 600), **sentence case**.
- Variants: `success`, `warning`, `danger`, `info`, `neutral`, `brand` → `bg-{x}-soft text-{x}-soft-foreground`. `outline` → `border border-border text-foreground` (used for *source* badges with an icon). `solid-danger` → `bg-destructive text-white` (for **Critical** only).
- Optional leading 6 px dot (`bg-{x}`) or 12 px icon. A status badge must still make sense in grayscale, so the text carries the meaning.
- Count badge (notifications): min 16 px circle, `bg-destructive`, white 11 px text, `99+` cap. It sits on the icon's top-right with a 2 px `card` ring.

### 11.7 Chip (removable token)

Used in group mapping (IdP groups) and in multi-selects.

- Height 28 px, `rounded-full`, `bg-muted`, `border border-border`. Primary text is `body-strong` 13 px; secondary text (provider name) is `caption` muted. The remove button is `x` 14 px, ghost, with `aria-label="Remove {name}"`.
- An *Add* trigger at the end of the list: `link` button with a `plus` icon.
- Duplicate or conflict: chip border `warning`, plus a `triangle-alert` icon and a tooltip explaining the conflict.

### 11.8 Card

- `bg-card rounded-xl border border-border shadow-card`.
- Header (optional): `px-5 py-4 border-b`, `card-title` on the left; a link or ghost actions on the right (*View all*, *Open audit*, the count "1 configured").
- Body `p-5`. A table inside a card goes edge to edge (no body padding); the first and last columns get 20 px padding.
- Footer (optional): `px-5 py-3 border-t bg-muted/40`, used for actions or notes.
- A card is **not** clickable as a whole unless it is a navigation card. In that case it gets the hover elevation, `cursor-pointer`, a focus ring, and its title is a real link.

### 11.9 KPI card

- Layout: icon tile (40 × 40, `rounded-[12px]`) + value (`kpi-value`) + label (`caps`, muted) underneath. Padding 20 px. Optional delta or trend line (`caption`).
- Icon tile colors: **neutral** by default (`bg-muted text-slate`), or `brand-soft` for the page's main metric. Use a **status-soft** tile only when the KPI *is* a status (for example *Active alarms > 0* → `danger-soft`; *Pending changes > 0* → `warning-soft`). Never use saturated solid tiles (mockup deviation, §20).
- Max 4 per row. All KPIs in a row share the same height.
- If clicking applies a filter or navigates, the whole card is a button/link with hover elevation.

### 11.10 Data table

The workhorse of Andor. Use one shared data table wrapper over BlazorBlueprint `BbDataGrid<T>` (shadcn `Table` look; sorting, filtering, selection and virtualization built in).

| Part | Spec |
|---|---|
| Toolbar | Above the table, inside the card, `px-5 py-4`. Left: search input (240–320 px) and filter selects, followed by the primary *Add* action. Right: view options and *Export*. This is the standard placement for list-page creation actions. |
| Header row | `caps` style (12/16, 600, UPPER, 0.04em), `text-muted-foreground`, height 40, `bg-card`, bottom border. **Sticky** when the table scrolls. Sortable columns show `arrow-up-down` → `arrow-up` / `arrow-down` and `aria-sort`. |
| Row | Height **48 px** (compact 40 px for audit/log views), `border-b border-border`. Hover `bg-accent/50`. Selected `bg-brand-soft`. Focusable when the row opens details. |
| Primary cell | Avatar or icon (32 px) + name (`body-strong`) + secondary line (`caption`, muted), for example *João Silva* / *j.silva · j.silva@example.com*. |
| Numeric / date cells | Right-aligned (numbers), `tabular-nums`. Dates show an absolute value with a relative tooltip, or the reverse for "last seen" style columns (§15.5). |
| Row actions | Clicking the row (or its name link) opens the detail. Show **at most one** inline ghost action (for example *Edit*) and put the rest in a `⋯` (`ellipsis`) `DropdownMenu`. Destructive items go last, after a separator, in `text-danger-text`. Do not use a row of *Edit / Disable / Delete* buttons (mockup deviation). |
| Selection | Checkbox column (40 px) only if bulk actions exist. When rows are selected, the toolbar is replaced by a **bulk action bar**: "3 selected · *Enable* · *Disable* · *Delete* · *Clear*". |
| Pagination | Server-side. 25 / 50 / 100 rows per page. Bottom-right: "1–25 of 312", prev/next, page size. Use virtualization (no pagination) for trees and for logs > 1000 rows. |
| States | **Loading:** 5 skeleton rows. **Empty (no data):** empty state (§11.20) with the primary action. **Empty (filtered):** "No results for 'xyz'" + *Clear filters*. **Error:** inline `Alert` (danger) + *Retry*. |
| Read-only rows | Federated users and system-managed entries show a `lock` 14 px icon + tooltip ("Managed by Corporate Active Directory"); edit actions are hidden. |

### 11.11 Tree

Used for devices, the logical tree and maps.

- Row height 32 px; indentation 16 px per level; `chevron-right` (rotates 90°) toggles. Each node has a type icon (§9.1) + name + optional status dot/badge + a count in `caption`.
- Selected node: `bg-brand-soft`, with a 2 px left `brand` indicator. Hover: `bg-accent/50`.
- Keyboard: WAI-ARIA *tree* pattern (arrows, Home/End, type-ahead, Enter to open). Lazy-load children; virtualize trees with more than 500 visible nodes (installations can have thousands of cameras).
- Drag and drop (reordering, moving devices) MUST always have a keyboard alternative (*Move to…* dialog).
- Search filters the tree and keeps the ancestors of matches expanded, with the matched text highlighted (`bg-warning-soft`).

### 11.12 Tabs

- shadcn `Tabs`, **underline** style for page-level sections: 40 px tall; active = `text-foreground` + 2 px `brand` underline; inactive = `text-muted-foreground`. A segmented (pill) style is allowed for small view switches inside a card (*Table / Grid*).
- Keep tab labels to one or two words. Never nest tabs within tabs.
- A tab that contains validation errors shows a `danger` dot.

### 11.13 Dialog, alert dialog, sheet

| | Dialog | AlertDialog | Sheet (side panel) |
|---|---|---|---|
| Use | Create/edit with ≤ 8 fields, short tasks | Confirmations (destructive, irreversible) | Inspecting or editing a record while keeping the list context; long forms |
| Width | md **560 px** (default) · lg 720 · sm 400 | sm **440 px** | **480 px** (default) · 640 wide |
| Shape | `rounded-2xl`, `shadow-dialog`, over `bg-overlay` | same | Full height, from the right, `rounded-l-2xl` |

Anatomy:

1. **Header** `px-6 pt-6`: `card-title` (18/28 600 in dialogs), with optional description (muted) underneath. A close `x` ghost icon button sits top-right (not in AlertDialogs).
2. **Error summary** (only after a failed submit): a danger `Alert` under the header that lists the problems as links to the fields. Focus moves to it.
3. **Body** `px-6 py-4`, scrolls internally; the maximum height is 85 vh.
4. **Footer** `px-6 pb-6 pt-2`, right-aligned: *Cancel* (ghost) and then the primary (default, or destructive in an AlertDialog). In edit dialogs, secondary destructive actions (*Delete*) go to the **left** of the footer as `destructive-ghost`.

Behavior: focus is trapped and moves to the first field (or to *Cancel* in destructive AlertDialogs). `Esc` closes, unless there are unsaved changes, in which case ask "Discard changes?". Clicking outside does **not** close a form dialog. Do not stack dialogs; replace the dialog or use a sheet.

### 11.14 Dropdown menu and context menu

- `rounded-lg`, `shadow-popover`, `p-1`. Items are 32 px tall, `rounded-md`, with an optional 16 px icon and a keyboard shortcut (`caption`, muted) on the right.
- Group items with labels (`caps`, muted) and separators. Destructive items go last, in `text-danger-text`.
- Disabled items stay visible, with a tooltip for the reason when it is not obvious.

### 11.15 Tooltip

- `bg-primary text-primary-foreground`, `caption`, `rounded-sm`, `px-2 py-1`, max width 280 px. Delay 400 ms; instant when moving between tooltips.
- Tooltips supplement; they never hold essential information or interactive content (use a `Popover` instead). Every icon-only button has one.

### 11.16 Toast (Sonner)

- Bottom-right, stacked, max 3. `bg-card`, `border`, `shadow-popover`, `rounded-lg`, status icon on the left, title (`body-strong`) + optional description + optional action.
- Variants use semantic status colors: success is green, info is blue (`info` / `info-soft` and their foreground tokens), warning is amber, and error is destructive red. Use the info variant for informational feedback; it displays the blue accent and info icon.
- Success and info toasts auto-dismiss after **5 s** (paused on hover/focus). **Errors do not auto-dismiss.**
- Use toasts for the result of an action the user just took ("User created", "Configuration saved"). Do not use them for validation errors (inline), system state (banner), or anything requiring a decision (dialog).
- `aria-live="polite"` (errors: `assertive`).

### 11.17 Alert (inline) and banner (page-level)

- **Alert:** in-content message. `rounded-lg`, `border`, `bg-{status}-soft`, `text-{status}-soft-foreground`, 16 px status icon, title + description + optional actions. Variants: info, success, warning, danger.
- **Banner:** full width under the topbar's accent bar, above the page header, 40 px tall. Reserved for **system-wide** states: *Configuration is read-only: another administrator (m.chen) is editing* · *Unsaved changes will be lost when your session expires in 2 min* · *Connection to the management server lost — retrying…*. At most one; it can be dismissed only when the state allows.

### 11.18 Progress, meter, stepper

- **Progress** (task completion): 6 px track `bg-neutral-300` (on dark: `white/15`), fill `bg-brand`, `rounded-full`, with a label and `%` (`tabular-nums`). Indeterminate: a sliding segment, or a spinner if reduced motion is on.
- **Meter** (capacity: storage, licenses): same track. Fill is `success` below 80%, `warning` from 80%, `danger` from 95% (thresholds configurable per metric). Always show the value as text.
- **Stepper** (wizards): 32 px circles connected by 2 px lines.

  | State | Look |
  |---|---|
  | Done | `bg-success` circle with a white `check` |
  | Partial | `warning` 2 px ring, number in `warning-text` |
  | To do | `border-input` ring, number muted |
  | Current | `brand` 2 px ring + `brand-soft` fill |

  Each step shows a label (`body-strong`) and a hint (`caption`, muted). Connector lines are `success` between done steps and `border` otherwise. Steps are clickable (the Andor order is a recommendation, not a lock). Use `aria-current="step"`.

### 11.19 Avatar

- 32 px (tables), 36 px (topbar). `rounded-full`, `bg-primary text-primary-foreground`, initials (1–2 letters, 12/600). Use a picture if available. System actors (*system*, *unknown*) use the `neutral-soft` background and a `bot` / `circle-help` icon.

### 11.20 Empty state

- Centered in its container, max width 420 px. A 48 px circle `bg-muted` with a 24 px icon, the title (`card-title`), a description (`body`, muted, 1–2 sentences explaining *why* it is empty and *what to do*), and the primary action. An optional `link` goes to docs.
- First-run empty states for whole pages MAY use the hero gradient banner (§8).

### 11.21 Skeleton and loading

- Skeleton blocks `bg-muted rounded-md` match the shape of the expected content. They appear only after **300 ms** (avoids flicker) and hold for at least 300 ms.
- Full-page spinners are not allowed, except on the initial app boot (the logo centered with a small spinner).
- Long operations (sync, import) show progress with stages and stay cancellable when the backend supports it.

### 11.22 Copy field, secret field, code value

- **Copy field:** read-only input in `font-mono` 13 px with `bg-muted` + an outline *Copy* button. Feedback: the icon changes to `check` and the tooltip says "Copied" for 2 s. Used for Redirect URI, Client ID and certificate thumbprints.
- **Secret field (write-only):** see §13.5.
- **Code value:** inline `font-mono` 13 px, `bg-muted`, `rounded-sm`, `px-1`. Use for identifiers in text (GUIDs, IPs). Long GUIDs truncate in the middle (`fec40ba6…183adf`) with a tooltip and copy.

### 11.23 Command palette (global search)

- Opened from the topbar search field or with `Ctrl+K` (`⌘K` on macOS). Uses the shadcn `Command` dialog, 640 px wide.
- Results are grouped by type (Pages, Devices, Cameras, Users, User groups, Settings), each with its domain icon (§9.1) and secondary text. Recent items appear when the query is empty.
- Keyboard first: arrows, `Enter` opens, `Esc` closes. The placeholder is "Search devices, cameras, users, settings…".

---

## 12. Shell patterns

### 12.1 Topbar (left → right)

1. **Logo zone** (at least 256 px, the sidebar width; it does **not** shrink when the sidebar collapses, see D-15): white AdasIT logo at 38 px height + 1 px divider + product label "Configuration" (`body-strong`). Clicking it goes to the Dashboard. The horizontal clear space is kept.
2. **Sidebar toggle**: ghost icon button `panel-left`, with `aria-expanded`.
3. **Global search trigger** (max 480 px, flexible): input look + `Ctrl K` hint (§11.23).
4. Flexible space.
5. **Pending changes group** (§12.2).
6. **System health**: 8 px status dot + "System healthy" (`caption`). It opens a popover with details per server/service.
7. **Notifications**: ghost icon button `bell` + count badge, which opens a popover list.
8. **Language**: ghost button `languages` + code ("EN"), which opens a menu of languages in their own names ("English", "Português").
9. **User menu**: avatar + name (`body-strong`) + secondary line (server or role, `caption`). Menu: *Change password*, *About*, separator, *Sign out*.

The topbar is always white and has the **accent bar** under it.

### 12.2 Pending changes: Save

This is the Andor configuration model. Changes are first **pending** (local to the session), then **saved** to the server. Saving applies them immediately: there is no separate activation step. The UI MUST make this state visible at all times.

| State | Indicator | Undo | Save |
|---|---|---|---|
| No changes | hidden (or "All changes saved" `caption`, muted) | hidden | hidden |
| Unsaved changes | `warning` dot + "3 pending changes" (link that opens the change list) | outline | `brand` |

- Navigating away with unsaved changes is allowed (changes are kept in the session). Signing out or a session timeout with unsaved changes triggers a confirmation.
- The pending count uses `aria-live="polite"`.

### 12.3 Sidebar navigation

- Groups (from the mockups): **Overview**, **Configuration**, **Identity**, **System configuration**. Group labels use the `eyebrow` style (Space Mono 11 px, UPPER, 0.12em), `sidebar-muted-foreground`, `px-5 pt-5 pb-2`.
- Item: 40 px tall, `mx-2 px-3 rounded-md`, 20 px icon + label (`body`, 14/20), `sidebar-foreground`.
  - Hover: `bg-sidebar-accent text-white`.
  - **Active:** `bg-sidebar-primary text-white font-semibold` + 3 px `sidebar-indicator` (Neutral) bar on the inner left edge + `aria-current="page"`.
  - Focus: 2 px `sidebar-ring`.
- **Collapsed rail (64 px)**: icons only, tooltips on the right, group labels replaced by 1 px separators; the footer shows a radial progress or hides.
- Items the user has no permission for are **hidden**, not disabled.

---

## 13. Interaction patterns

### 13.1 Create, read, update, delete

| Object complexity | Create | Edit | View |
|---|---|---|---|
| Simple (≤ 8 fields): user, group mapping entry, client application | **Dialog** from the page-header *Add* button | Same dialog, pre-filled | Row in the table |
| Complex (sections, tests, many fields): identity provider, user group with permissions | **Full page** (or wizard), with breadcrumb | Same page | Detail page with tabs |
| Inspect without leaving the list: audit entry, device, alarm | — | — | **Sheet** or expandable row |

- After creating: close the dialog, show a success toast ("User 'j.silva' created"), highlight the new row (`bg-brand-soft`, fading after 2 s) and keep the list filters.
- Optimistic UI is allowed only for reversible, low-risk toggles. Everything else waits for the API.

### 13.2 Forms and validation

- Validate **on blur** for format, **on submit** for everything, and **as you type** only for password rules and search.
- Client-side validation mirrors the API rules. The API is the source of truth: server validation errors (RFC 9457 *problem+json* with field errors) map to the corresponding fields. Unknown errors go to the dialog's error summary.
- Submit is **never disabled** for invalid forms. Let the user submit, then show the errors. (Disabled submit buttons hide the reason.) Disable submit only while a request is in flight.
- Dirty-state guard: leaving a dirty page or dialog asks "Discard unsaved changes?" with *Keep editing* and *Discard* (destructive).
- Long forms use a **sticky action bar** at the bottom of the content area (`bg-card border-t shadow-card`) that appears once the form is dirty: "Unsaved changes · *Cancel* · *Save*".

### 13.3 Filters and search

- The table search filters as you type (debounced 300 ms), case-insensitively, across the primary columns. The placeholder lists the searchable fields ("Search name, username or email").
- Filters are selects showing "All …" by default. Active filters are reflected in the **URL query string**, so views are shareable and survive a reload.
- Show a *Clear filters* link when any filter is active.

### 13.4 Destructive and high-impact actions

- Every delete, disable of a provider or directory, password reset, or revoke goes through an **AlertDialog**:
  - **Title:** the action and the object: *Delete user "j.silva"?*
  - **Body:** consequences in plain language (*"j.silva will be signed out and can no longer access the system. This can't be undone."*) and impact counts when known (*"23 users sign in through this provider."*).
  - **Buttons:** *Cancel* (focused by default) + destructive with the explicit verb (*Delete user*).
- For **high-impact** actions (deleting an identity provider that is in use, removing the last administrator), add **type-to-confirm**: the user types the object name.
- Prefer **Disable** over **Delete** where the domain supports it, and offer it in the dialog as an alternative.
- Safety rules are enforced by the API (for example "you cannot delete or disable yourself" or "at least one active administrator"). The UI hides or disables the action with an explanation.

### 13.5 Secrets (write-only)

Passwords, client secrets and private keys:

- **On create:** a password input with a show/hide toggle (`eye` / `eye-off`, `aria-pressed`).
- **After save:** the value is never shown or returned by the API. The field shows a read-only state: `lock` icon + "Secret is set · last changed 2026-03-02" + an outline **Replace** button. *Replace* turns it back into an empty input with *Cancel*.
- Never pre-fill secret fields, never put secrets in URLs, logs, toasts or audit details, and set `autocomplete="new-password"` on admin secret inputs.

### 13.6 Test connection (identity providers)

- Use an outline button **Test connection** next to the connection section; it does not require saving.
- Result appears inline under the button. Success: `success` Alert + details (server, latency, number of users or groups found). Failure: `danger` Alert + an understandable cause + technical detail in an expandable `<details>` (`font-mono`).
- While testing, the button shows the loading state; other fields stay editable.

### 13.7 Ordering and priority (group mapping)

- Order = priority (1 = highest). It is shown as the first column (`tabular-nums`).
- Reorder via a drag handle (`grip-vertical`) **and** up/down buttons (`chevron-up` / `chevron-down`, ghost icon, disabled at the ends) for keyboard and screen-reader users. Announce moves with `aria-live` ("Operator Group moved to position 1").
- Policy controls related to the whole list (for example *When no group matches: Deny sign-in (recommended)*) sit in the card toolbar, right-aligned, with the recommended option labelled "(recommended)".

### 13.8 Federated and managed objects

- Users from an identity provider are **read-only** in Andor. Show the source badge and a lock with an explanation. Editable fields (if any, such as a local group override) are explicitly labelled.
- A footnote under the table explains the model: *"Users from identity providers are created automatically at first sign-in…"* (`caption`, muted).

### 13.9 Permissions

- The UI is permission-aware via claims from the API. **Hide** navigation and pages the user can never access. **Disable with a tooltip** for actions on visible objects that the user currently can't perform.
- Never rely on the UI for security. Every rule is enforced by the API.

### 13.10 Concurrency and session

- If another administrator holds the configuration lock, show a **banner** (§11.17) and render editable controls as read-only.
- Session expiry: a warning dialog **2 minutes** before expiry with *Stay signed in* (default) and *Sign out*. After expiry, return to sign-in and then back to the same page.
- Network loss: a banner "Connection lost — retrying…" with an automatic retry; pending (unsaved) changes are kept.

### 13.11 Errors

| Situation | Pattern |
|---|---|
| Field validation | Inline error under the field (§11.4) |
| Form submit failed (non-field) | Error summary Alert in the dialog or at the top of the form |
| Action failed (e.g. delete) | Error toast with the reason + *Retry* when meaningful |
| Section failed to load | Inline danger Alert in the card + *Retry*; the rest of the page keeps working |
| Page not found / no access | Full-page empty state (404 / 403) with a link back to the Dashboard |
| Unexpected error | Full-page error with a correlation ID (`font-mono`, copyable) and *Reload* |

---

## 14. Sign-in and authentication screens

### 14.1 Layout

- **Page:** `bg-background`. **Header:** ink (`bg-topbar`, `#1F1530`, the dark start of `--gradient-hero`), 64 px, white logo at 48 px height on the left; on the right *Help* (`link`) and the language menu. The 2 px **accent bar** runs under the header across the full width.
- **Card:** centered, max width **1120 px**, min height 640 px, `rounded-3xl`, `shadow-login`, `overflow-hidden`, with two equal columns (≥ 1024 px). Below 1024 px the hero column is hidden.
- **Hero column (left):** `--gradient-hero`, padding 56 px, white text, a 1 px `spectral-line` at the top edge.
  - Eyebrow (Light Purple, `eyebrow`): **"VMS IDENTITY"** (text pending product naming, Q2).
  - Headline (`display-xl`, white): **"Protection begins with trust."**
  - Lead text (`body-lg`, `#E6E6E6`): *Securely access your video management environment.*
  - 2–3 benefit rows: a 36 px circle with a 1 px `purple-light/40` border and a `check` icon, title (`body-strong`, white) + text (`body`, `#E6E6E6`).
  - Footer (`caption`, `#9C9BB2`): product line.
- **Form column (right):** `bg-card`, padding 56 px, content max width 420 px.
  - Eyebrow (`eyebrow`, `text-brand`): **"WELCOME BACK"**.
  - Title (`page-title` style, Space Mono UPPER): **"Sign in to your account"**.
  - Description (`body`, muted): *Choose how you want to sign in.*
  - Fields (44 px): *Email or username*, *Password* (show/hide toggle; *Forgot password?* `link` right-aligned on the label row, shown only if self-service reset is enabled).
  - **Sign in**: `brand` button, `lg` (48 px), full width.
  - Divider: "or continue with" (`caption`, muted, lines on both sides).
  - External providers, as one **outline** `lg` button per enabled method, full width: icon + "Sign in with Windows" (right side: "Active Directory / Kerberos", `caption` muted); "Sign in with {IdP display name}". The order follows the admin configuration.
  - Footer row (`caption`, muted): environment (`success` dot + "Environment: Production · HQ-VMS-01") on the left; "Protected by HTTPS · OIDC + PKCE" on the right. Under it: `©AdasIT all rights reserved · v{version}`.

### 14.2 States

| State | Spec |
|---|---|
| Wrong credentials | Danger Alert above the fields: "Incorrect username or password." Never reveal which part is wrong or whether the account exists. Focus goes to the alert; the password field is cleared. |
| Account locked / disabled | Same generic message, plus "If the problem persists, contact your administrator." Do not reveal the lockout to unauthenticated users unless policy allows. |
| Signing in | *Sign in* shows its loading state; inputs are read-only. |
| **MFA (OTP)** | The form column swaps to: eyebrow "VERIFICATION", title "Enter your code", description with the masked target, a **6-slot OTP input** (shadcn `InputOTP`, 48 px slots, `font-mono`) that auto-submits on the 6th digit, *Verify* (`brand`), and the links *Use another method* and *Back*. |
| Must change password | Title "Set a new password". New + confirm fields; a live **rules checklist** (each rule with `circle` → `circle-check` in `success`); a 4-segment strength meter (danger → warning → success). The rules come from the API policy. |
| External IdP redirect | Button loading state, then a full redirect. On return with an error, show a danger Alert with the IdP's error description. |
| Session expired | Info Alert: "Your session expired. Sign in again to continue." |

---

## 15. Content, voice and terminology

### 15.1 Voice and tone

- **Clear, calm, precise.** Talk like an expert colleague: no hype, no blame, no jokes.
- Use **"you"** for the user and **"we"** sparingly for the system. The company is always written **AdasIT**.
- Be short: sentences under 20 words, one idea per sentence. Front-load the important word.
- Use active voice: "Save your changes before leaving", not "Changes should be saved…".

### 15.2 Capitalization and punctuation

- **Sentence case everywhere**: titles, buttons, labels, menus, tabs, column headers (headers are rendered uppercase by CSS, but the source string is sentence case).
- Proper nouns and product names keep their own casing: Microsoft Entra ID, OIDC, AdasIT.
- No period at the end of labels, buttons, titles or single-sentence helper text. Use periods in multi-sentence descriptions and messages.
- Use the ellipsis character `…` for truncation and for actions that open a further step ("Move to…"). Use the en dash `–` for ranges and `·` as a metadata separator.

### 15.3 Terminology (glossary)

| Use | Don't use | Notes |
|---|---|---|
| Save | Apply, Store, Commit | Persists pending changes on the server |
| Pending changes | Unsaved changes, Dirty | Topbar indicator |
| User group | Role, Profile | Andor permission container |
| Identity provider (IdP) | SSO provider, OAuth server | Use "IdP" only where space is tight |
| Group mapping | Role mapping | |
| Sign in / Sign out | Log in, Login, Logon, Log off | "Sign-in" as a noun or adjective |
| Device | Hardware, Unit | Generic; use the specific type when known (camera, encoder…) |
| Camera | Channel | |
| Delete | Remove, Erase | "Remove" only for taking an item out of a list without deleting it (e.g. a chip) |

### 15.4 Messages

- **Error formula:** *what happened* + *why (if known)* + *what to do*. Example: "Couldn't connect to dc01.corp.local:636. The server didn't respond within 10 seconds. Check the address and that port 636 is open." Never show raw exception text as the main message; put it in an expandable "Technical details".
- **Success:** name the object and the result: "User 'j.silva' created", not "Operation successful".
- **Empty states:** explain and invite: "No identity providers yet. Add one so users can sign in with their organization account."
- **Confirmations:** see §13.4.

### 15.5 Numbers, dates and times

- Format with the user's locale (`Intl`). Use the 24-hour clock unless the locale requires 12-hour.
- Tables show **absolute** dates and times (`2026-10-15 09:12`) with the relative time in a tooltip. Activity feeds show **relative** time ("2 min ago") with the absolute time in a tooltip.
- Audit and log views show the time zone (server time zone, labelled) and allow switching to local time.
- Use locale formatting for percentages and units (`Intl.NumberFormat`), with a space between value and unit (`10 s`, `500 GB`). Use thousands separators per locale.

---

## 16. Accessibility

Target: **WCAG 2.2 level AA**. Accessibility is part of the definition of done for every UI change.

### 16.1 Checklist

- [ ] Text contrast ≥ 4.5:1 (≥ 3:1 for ≥ 18.66 px bold / 24 px). UI component boundaries and meaningful graphics ≥ 3:1 (§4.8).
- [ ] Every interactive element is reachable and operable by keyboard, in a logical order, with **no keyboard traps** (except modal focus traps with `Esc`).
- [ ] **Visible focus** on every interactive element (§16.3), never removed.
- [ ] A **skip link** ("Skip to main content") is the first focusable element. Landmarks: `header`, `nav` (sidebar, `aria-label="Main"`), `main`.
- [ ] One `h1` per page; headings in order; the page `<title>` is "{Page} · Configuration · AdasIT".
- [ ] All inputs have visible labels (`<label for>`). Errors are linked with `aria-describedby` and fields use `aria-invalid`.
- [ ] Status is not conveyed by color alone (text and/or icon too).
- [ ] Icon-only buttons have an `aria-label` and a tooltip.
- [ ] Target size ≥ **24 × 24 px** (WCAG 2.5.8); prefer 32+ px.
- [ ] Dynamic updates (pending changes, toasts, test results, reorder) are announced via `aria-live`.
- [ ] Usable at **200% zoom** and with 320 px reflow for text content (tables may scroll).
- [ ] `prefers-reduced-motion` is respected.
- [ ] Complex widgets follow WAI-ARIA APG patterns (tree, tabs, combobox, dialog, menu, grid). Radix provides most of these; don't break them.
- [ ] Automated checks (axe) run in component tests and E2E; manual screen-reader smoke tests use NVDA + Chrome/Edge.

### 16.2 Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl/⌘ + K` | Global search |
| `Ctrl/⌘ + S` | Save pending changes (when available) |
| `Esc` | Close the popover, dialog or sheet |
| `?` | Show keyboard shortcuts (dialog) |

Shortcuts never override browser or screen-reader defaults and are listed in the help dialog.

### 16.3 Focus

- On light surfaces: `outline: 2px solid var(--ring)` (AdasIT Purple) with `outline-offset: 2px`.
- On dark surfaces (sidebar, hero): `--sidebar-ring` (Light Purple).
- On `brand` or `primary` buttons, the 2 px offset keeps the ring separated from the fill.

---

## 17. Internationalization

- **English (en)** is the source language. The POC also ships **Brazilian Portuguese (pt-BR)** and **German (de)**; further Andor languages follow the legacy translation set (see `docs/legacy/`).
- All strings live in resource files (`.resx` read through `IStringLocalizer`) with **namespaced keys** (`Users.Table.Columns.LastSignIn`). No concatenation; use format placeholders and separate keys for singular and plural (`PendingChanges.One` = "{0} pending change", `PendingChanges.Other` = "{0} pending changes").
- Layouts tolerate **+40% text expansion** (German, Portuguese). Buttons and tabs grow; never fix their widths. Truncate with a tooltip as a last resort.
- Language names appear in their own language ("Português (Brasil)", "Deutsch"). The choice persists in local storage for the POC and is shared by sign-in and portal screens.
- Use logical CSS properties (`ms-*`, `me-*`, `ps-*`, `pe-*`, `start`, `end`) so RTL can be added later (Q6). Directional icons (chevrons, arrows) flip in RTL.
- Use the selected per-circuit locale for date and number formatting; restore it around resource lookups so one circuit cannot affect another.
- Never put text inside images or icons.

---

## 18. Data visualization

- Library: BlazorBlueprint `BbChart` (shadcn `Chart` equivalent), themed with the `--chart-*` and status tokens.
- Prefer **numbers and meters** over charts in a configuration tool. Use a chart only when the shape of the data matters (distribution, trend).
- **Donut** (device health): ring 12 px, center value (`kpi-value`) + label (`caption`), legend on the right with dot + label + value. Status colors only. Max 5 segments; group the rest as "Other" (`chart-6`).
- **Bar** charts: bars `rounded-t-sm`, gap ≥ 25% of bar width, gridlines `border` dashed, axis labels `caption` muted, no 3D, no shadows.
- Every chart has a text alternative: a visible legend with values, or a "View as table" toggle. Tooltips are keyboard reachable.

---

## 19. Implementation guide

The web client is **Blazor (ASP.NET Core, .NET 10), Interactive Server**. See [ADR-0003](../adr/0003-web-front-end-blazor-interactive-server.md). The shadcn/ui design language in this document (§11) is implemented by **BlazorBlueprint**, a Blazor port of shadcn/ui that uses the same token names. A shadcn component name in this document maps to the `Bb`-prefixed component of the same name, for example `Tabs` → `BbTabs` and `AlertDialog` → `BbAlertDialog`.

### 19.1 Stack (UI layer)

| Concern | Choice |
|---|---|
| Framework | Blazor Web App, **global Interactive Server** render mode (`src/Frontend/Andor.Web`) |
| Components | **BlazorBlueprint** (`BlazorBlueprint.Components`), themed only through `tokens.css` |
| Styling | **Tailwind CSS v4** via the **standalone CLI** run by MSBuild (`build/Tailwind.targets`). No Node.js in the build. |
| Icons | `BlazorBlueprint.Icons.Lucide`: `<LucideIcon Name="server" Size="20" StrokeWidth="1.75" />` |
| Fonts | Inter (variable) and Space Mono, self-hosted in `Andor.SharedUi/wwwroot/fonts`, served with the library font CSS under `_content/Andor.SharedUi/` |
| Tables | `BbDataGrid<T>` (sorting, filtering, selection, virtualization) / `BbDataTable<T>` for simple lists |
| Forms | `EditForm` + `BbFormField*` components + DataAnnotations/FluentValidation; rules aligned with API validation |
| Charts | `BbChart` themed with the `--chart-*` and status tokens |
| Toasts / dialogs | `BbToastProvider` + `ToastService`, `BbDialogProvider` (declared once in `MainLayout`) |
| i18n | `IStringLocalizer` + `.resx` per component area, namespaced keys |
| Testing | bUnit (components) + `WebApplicationFactory` (host) + Playwright with axe and visual snapshots of key screens |
| Hosting | Own container image / installer; added to the .NET Aspire AppHost at development time (ADR-0003) |

### 19.2 Token usage

`docs/design/tokens/tokens.css` is the single source of truth. It is imported, not copied:

```css
/* src/Frontend/Andor.SharedUi/Styles/app.css, imported by each host's Styles/app.css */
@import "tailwindcss" source("..");
@import "../../../../docs/design/tokens/tokens.css";
```

Stylesheet order in `App.razor` matters: `blazorblueprint.css` → `_content/Andor.SharedUi/css/fonts.css` → `css/app.css` → scoped styles. BlazorBlueprint declares the cascade layers, so our `utilities` layer and the unlayered `:root` tokens win over the library defaults.

```razor
@* ✅ semantic tokens and library components *@
<BbButton Class="@UiClasses.BrandButton">Save</BbButton>
<BbBadge Variant="BadgeVariant.SoftSuccess">Active</BbBadge>
<h1 class="type-display text-2xl">@L["Users.Title"]</h1>
<p class="text-muted-foreground max-w-[72ch]">@L["Users.Description"]</p>

@* ❌ forbidden *@
<button style="background:#6639A6">Save</button>
<span class="bg-red-500 text-white">Offline</span>
<h1 class="uppercase">USERS</h1>   @* caps typed in the string / no display class *@
<span class="text-purple-dark">Error</span>
```

- BlazorBlueprint has no `brand` button variant. Use `UiClasses.BrandButton` (`Components/Ui/UiClasses.cs`) on a default `BbButton`, and only for *Sign in* and *Save* (D-02).
- Shared recipes (cards, step markers, page header) live in `Components/Ui`. Add a recipe there instead of repeating long class lists.
- Tailwind scans `.razor` and `.cs` files. Write class names as complete literals (`"bg-success"`), never built by concatenation (`"bg-" + status`), or they are not generated.
- For `aria-*` attributes pass strings (`aria-expanded="@(open ? "true" : "false")"`). A Blazor `bool` value of `false` removes the attribute.

### 19.3 Guardrails (automated)

- CI grep: fail on hex colors and `rgb(`/`hsl(` in `src/**/*.{razor,cs,css}` (outside `tokens.css` and `fonts.css`), on Tailwind default palette classes (`(bg|text|border|ring|fill|stroke)-(red|blue|green|gray|slate|zinc|…)-\d+`), and on `purple-dark` outside the accent bar and sidebar.
- `/design` route (component preview) shows the tokens and BlazorBlueprint components in their states. It is the living version of this document and is used for visual checks.
- Visual regression snapshots (Playwright) for the shell, sign-in, the Users list, a dialog and a destructive confirmation.
- Build: `TreatWarningsAsErrors` and `latest-recommended` analyzers are on for every project.

### 19.4 Definition of done (UI)

1. Uses only components and tokens from this document.
2. All states implemented (loading, empty, error, disabled, read-only, permission).
3. Strings are externalized (en + pt) and verified at +40% length.
4. Keyboard and screen-reader pass; axe has no violations.
5. Matches the page template (§6.4) and the patterns (§13).
6. Screenshots at 1440 and 1280 px are attached to the PR.

### 19.5 Implementation status (POC)

| Area | Status |
|---|---|
| Shell: topbar, accent bar, sidebar (expanded / collapsed), skip link, pending-changes group, language and user menus | Built (sample data) |
| Dashboard, `/design` preview, placeholder pages for all navigation entries | Built |
| Responsive auto-collapse below `lg` and off-canvas sidebar (`Sheet`) below `md` (§6.3) | Not yet; the sidebar has a manual toggle only |
| Command palette (§11.23), notifications and health popovers | Not yet |
| Standalone sign-in skeleton at `/login` (PBI 511544) | Built; credentials are never submitted, no authentication, external methods hidden unless configured |
| en/de/pt-BR resources (§17) | Sign-in, portal shell, user management and design preview support live switching and persisted preference |

The sign-in skeleton keeps a disabled *Forgot password?* placeholder to satisfy PBI
511544's field inventory. It does not enable or advertise self-service recovery (§14.1);
the preview notice and tooltip explain that recovery and authentication are unavailable.
External methods, when explicitly configured, are disabled previews too. The environment
footer reports the actual host environment and configured server name, without a fake
health indicator. The protection caption describes the planned authentication flow.

---
## 20. Mockups: what to keep, what to change

The mockups are **valuable for information architecture, flows and copy**. Their visual layer predates the design system and is **non-normative**. Do not copy their CSS.

### 20.1 Keep (validated by this design)

- Navigation IA: Overview / Configuration / Identity / System configuration, and the item list.
- The **pending changes → Save** model in the topbar.
- List pages with KPIs + filter toolbar + table + explanatory footnote.
- Users: one group per user, federated users read-only, source shown per user, statuses (Active, Must change password, Disabled, Locked).
- Identity providers (Microsoft Entra ID, Amazon Cognito, generic OIDC), Redirect URI with *Copy*, external address, secrets write-only.
- Group mapping: priority order, chips per IdP group with provider name, duplicate warning, "When no group matches: Deny sign-in (recommended)".
- Audit: filters (period, category, user, result), expandable rows, CSV export, immutable, source IP.
- Sign-in: two-column card, hero message, local + Windows + IdP options, MFA OTP, environment footer, "Protected by HTTPS · OIDC + PKCE".
- Dialog footer order (*Cancel* then primary, right-aligned) and the error region at the top of dialogs.

### 20.2 Change (deviations to fix)

| # | Mockup | This design | Rule |
|---|---|---|---|
| M1 | Brand block with a logo on a plate; text "Configuration" | Purple topbar with the white AdasIT logo + "Configuration" label | §3.2, §12.1 |
| M2 | Headings in **Barlow Condensed** | Space Mono 700 uppercase (`type-display`) for page titles; Inter for card titles | §5 |
| M3 | Variable `--red` actually set to a blue, used for links and focus | `--link` and `--ring` = AdasIT Purple; semantic names only | §4.4 |
| M4 | Violet used as **the** primary for every action (*Add user*, *Add identity provider*) | `default` (Ink) for page primaries; violet (`brand`) only for *Sign in* and *Save* | §11.1, D-02 |
| M5 | Ad-hoc colors `#2F9E6B`, `#E8A317`, `#F5A623` | `success`, `warning` tokens | §4.4 |
| M6 | Saturated solid KPI tiles (violet, orange, red, navy) | Neutral tiles; status-soft only when the KPI is a status | §11.9 |
| M7 | Brand-like red for *Delete* buttons, *Critical*, *Disabled*, *Offline*, and the bell badge | Functional `destructive` `#DC2626`; *Disabled* = neutral | R2, §4.5 |
| M8 | Inline *Edit / Disable / Delete* buttons on every row | Row click / *Edit* + `⋯` menu with destructive items last | §11.10 |
| M9 | Hand-drawn inline SVG icons | Lucide (`LucideIcon`) | §9 |
| M10 | Native `<select>` filters | `BbSelect` / `BbCombobox` | §11.3 |
| M11 | Source badges colored (IdP = yellow) | Neutral outline badge + source icon | §4.5 |
| M12 | *Must change password* in violet | `info` badge | §4.5 |
| M13 | Breadcrumb right-aligned on the title row; subtitle inline after the title | Breadcrumb above the title (depth ≥ 2 only); description under the title | §6.3 |
| M14 | Language as a full `<select>` in the topbar | Compact `languages` menu button | §12.1 |
| M15 | Sign-in inputs 52 px / CTA 54 px, headline in Barlow | 44 px / 48 px; Space Mono display | §14 |
| M16 | Accent supergraphic shipped as a PNG (`supergraphic.png`) | CSS gradient `--gradient-accent-bar` | R7, §8 |
| M17 | Topbar 60 px, sidebar 250 px | 56 px / 256 px (Tailwind grid) | §6.2 |
| M18 | Strings hard-coded in JS, partially translated | i18n resources, ICU plurals | §17 |

### 20.3 Screenshot index

| File | Screen |
|---|---|
| `01-login.png` | Sign-in |
| `02-dashboard.png` | Dashboard |
| `03-users.png` | Users |
| `05-identity-providers.png` | Identity providers |
| `06-group-mapping.png` | Group mapping |
| `07-audit.png` | Audit |
| `08-devices.png` | Devices |
| `09-user-groups.png` | User groups |

---

## 21. Decision log

| ID | Decision | Rationale | Sources | Status |
|---|---|---|---|---|
| D-02 | `primary` and `brand` are AdasIT Purple; `brand` only for *Sign in* and *Save* | Keeps the brand CTA special and the UI calm | — | **Proposed** (Q1) |
| D-03 | Ink → Deep Purple gradient for the sidebar, Dark Purple for the accent bar end; functional red `#DC2626` for errors and destructive actions | Errors must not read as brand | — | Accepted |
| D-06 | Light theme default; sidebar always dark; dark theme tokens provisional | Admin tool used in offices; matches the mockups | — | Accepted |
| D-08 | Accent bar (light purple → purple → dark purple), as CSS | Brand accent bar | — | Accepted |
| D-09 | shadcn/ui + Tailwind v4 + Radix as the component baseline | shadcn/ui is the baseline stack | — | Accepted |
| D-10 | English source strings, sentence case, uppercase via CSS | i18n-safe | — | Accepted |
| D-11 | Links and focus use AdasIT Purple (not Info Blue as in the mockups) | Fewer competing accents | — | Accepted |
| D-12 | Self-hosted fonts and assets; no CDNs | On-prem, often offline installations | — | Accepted |
| D-13 | Default UI text 14 px, controls 36 px, rows 48 px | Dense admin tool; shadcn defaults | — | Accepted |
| D-14 | Blazor Interactive Server + BlazorBlueprint (shadcn/ui port) + Tailwind v4 standalone CLI implement D-09 | .NET team, business rules move to the API, no Node.js toolchain; same tokens and component names as shadcn/ui | ADR-0003 | **Proposed** |
| D-15 | Topbar logo zone is at least the sidebar width and does not shrink when the sidebar collapses | The logo at 38 px height plus "Configuration" is wide, and the logo must not be cropped | — | Accepted |

---

## 22. Open questions

| ID | Question | Owner | Default until answered |
|---|---|---|---|
| Q5 | Is a dark theme required for Andor (control-room use)? | PO / UX | Light only |
| Q6 | Languages for the POC and target: is RTL (e.g. Arabic) required? | PO | en + pt-BR + de, RTL-ready CSS |
| Q7 | Supported browsers and minimum resolution (Edge/Chrome only? 1280 × 720?). | PO / Architecture | Evergreen Chromium + Firefox, 1280 × 720 |

---

## 23. Changelog

| Version | Date | Change |
|---|---|---|
| 0.1 | 2026-05 | First complete draft. |
| 0.2 | 2026-05 | Implementation moved to Blazor + BlazorBlueprint (§19 rewritten, §9/§11/§17/§18 references updated, D-14). Logo zone corrected after the first build (§12.1, D-15). |
