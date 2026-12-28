---
name: NLK FTP Reports
description: A LAN report archive reader and complaint verification console
colors:
  canvas: "#0b0b12"
  canvas-light: "#f5f5f8"
  secondary: "#11111c"
  secondary-light: "#ffffff"
  surface: "#1a1a2e"
  surface-light: "#eaeaef"
  surface-hover: "#22223a"
  surface-hover-light: "#dddde5"
  ink: "#e8e8f0"
  ink-light: "#1a1a22"
  ink-secondary: "#8888a0"
  ink-secondary-light: "#555570"
  ink-muted: "#9494ae"
  ink-muted-light: "#5f5f79"
  accent: "#f0d060"
  accent-light: "#c8962e"
  accent-ink: "#f0d060"
  accent-ink-light: "#8c5418"
  accent-glow: "rgba(240, 208, 96, 0.15)"
  accent-glow-light: "rgba(200, 150, 46, 0.12)"
  accent-highlight: "rgba(215, 168, 74, 0.32)"
  accent-highlight-light: "rgba(200, 150, 46, 0.26)"
  accent-highlight-strong: "rgba(215, 168, 74, 0.35)"
  accent-highlight-strong-light: "rgba(200, 150, 46, 0.32)"
  success: "#5a9a4a"
  success-light: "#356d28"
  warning: "#e0a040"
  warning-light: "#8c5418"
  error: "#e05060"
  error-light: "#b02838"
  line-subtle: "rgba(255, 255, 255, 0.06)"
  line-subtle-light: "rgba(0, 0, 0, 0.08)"
  line-accent: "rgba(240, 208, 96, 0.25)"
  line-accent-light: "rgba(180, 140, 40, 0.25)"
typography:
  display:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "1.1rem"
    fontWeight: 700
  headline:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.95rem"
    fontWeight: 700
    letterSpacing: "-0.02em"
  title:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.85rem"
    fontWeight: 600
  body:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.78rem"
  subtitle:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.72rem"
  control:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.68rem"
    fontWeight: 600
  label:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.6rem"
    fontWeight: 700
    letterSpacing: "0.08em"
  micro:
    fontFamily: "Inter, Segoe UI, system-ui, sans-serif"
    fontSize: "0.56rem"
    fontWeight: 600
  mono:
    fontFamily: "Roboto Mono, JetBrains Mono, Fira Code, Consolas, monospace"
    fontSize: "0.78rem"
rounded:
  sm: "6px"
  md: "10px"
  lg: "16px"
components:
  button-primary:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.canvas}"
    rounded: "{rounded.sm}"
    padding: "7px 13px"
  button-ghost:
    backgroundColor: "transparent"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "7px 13px"
  badge:
    rounded: "20px"
    padding: "2px 7px"
  input:
    backgroundColor: "{colors.canvas}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "5px 8px"
  panel:
    backgroundColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "14px 16px"
  day-toggle:
    backgroundColor: "transparent"
    textColor: "{colors.ink}"
    padding: "6px 10px"
  theme-toggle:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink-muted}"
    width: "36px"
    height: "28px"
---

# Design System: NLK FTP Reports

<!-- impeccable:design-map -->
Name: NLK FTP Reports
Colors: primary: accent #f0d060; surface: surface #1a1a2e; accent-text: accent-ink #f0d060; accent-wash: accent-glow rgba(240, 208, 96, 0.15) (+7 more in the sidecar)
Fonts: Inter (display, headline, title, body, subtitle, control, label, micro); Roboto Mono (mono)
Type sizes: display 1.1rem, headline 0.95rem, title 0.85rem, body 0.78rem, subtitle 0.72rem, control 0.68rem, label 0.6rem, micro 0.56rem, mono 0.78rem
Radius: sm 6px, md 10px, lg 16px
North Star: "The Operator's Console."
Rules:
- The Accent-Glow Rule. Gold never paints a large field.
- The Muted-Label Rule. Labels, timestamps and counts use Muted Ink, never a neutral gray introduced ad hoc.
- The Match Highlight Rule. Every generated `<mark>` in the ticket detail uses Match Highlight (`--accent-highlight-strong`) with Primary Ink, never the browser's default yellow.
Don't:
- Don't introduce new responsive behavior, carousels, or stacked-card replacements for the tables — this is a dense console, not a mobile-first site.
- Don't use decorative `rgba()` literals for accent highlights; use `--accent-highlight` / `--accent-highlight-strong` and the review-note tokens.
- Don't fill large surfaces with gold; reserve it for actions, focus and evidence.
- Don't replace hairline borders with heavy shadows or hard offset shadows.
- Don't add kicker labels, section numbering, gradient text, glass blur as decoration, or emoji-as-icons.
- Don't change factual copy (`Verified`, `Not found`, `Advised Bank`, column meanings) without checking the workflow contract in `README.md`.
Do:
- Do keep every color in frontmatter tokens; light-theme overrides belong in `[data-theme="light"]` with the same role names.
- Do use the mono stack for card numbers, accounts, traces, hashes and report text.
- Do print masked cards and parenthesized reversals exactly as captured.
- Do keep all status labels as words plus color, with a 2px gold focus ring on every interactive element.
- Do use native `<button>` elements for clicks, including table headers and day dividers.
- Do keep the two existing breakpoints and the 760px table minimum; they are the whole responsive system today.
- Do slow spinners under `prefers-reduced-motion` rather than removing feedback.
- Do suppress the browser's default focus box on programmatically focused page headings; keep the 2px gold ring on interactive controls.
- (+1 more)
Components (16): Buttons, Badges and chips, Inputs and filters, Tables, Evidence cards, Dialogs, Theme toggle, BSS Compare Strip, Primary Button, Ghost Button, Status Badge, Field Input, Evidence Panel, Day Divider, Sortable Header, Theme Toggle
Map: README.md
Full: .impeccable/design-full.md (read a section when you need its detail)

## Tickets page layout

The tickets page is a single scrollable pane (20px 24px 32px padding) with a wrapping action row, filter strip, hint line and a horizontally scrollable table with a 760px minimum at the 900px breakpoint. Day dividers collapse groups by local date for Tx date and Submitted sorting.

The expanded detail row opens with a header row: `Ticket #` plus `REVERSAL` and `Processed` chips on the left, a muted subtitle (`MatchBasis · Confidence · Status · verified …`) that also carries the `AccountBased` confirm note, and the `Show overlay` ghost button on the upper right. Other review reasons stay as colored notes beside that button; overlay feedback appears directly below the header row.

The `Matched row` title carries a muted source hint (`file · line N`) and its tiles use a 145px minimum column with an 18px column gap so the Date / Time value clears Seq no. The BSS compare strip below keeps the five copyable lookup fields and `Mark processed` / `Processed ✓`; `Show context` and `Reprocess` sit at the bottom right.
