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

## Overview

**Creative North Star: "The Operator's Console."**

This is an instrument panel for people who read reports all day, not a marketing surface. The screen is organized around getting from an archive entry to a verified transaction line to a sheet row with the fewest possible moves. Chrome recedes; data is the subject. Density is intentional — small labels, compact rows, and tabular numerals let an analyst keep a full working set in view — while a single warm accent marks the actions and the evidence that matters.

The visual language is restrained and product-specific: a dark console by default with a light variant for bright offices, hairline borders, muted metadata, and semantic status colors that never rely on color alone (`Verified`, `Needs review`, `Not found`, `Failed` are always written out). It is not a generic dashboard template, a neobrutalist toy, or a consumer app borrowing finance-industry clichés. Matches are shown with a soft glow or highlight behind the actual text rather than with large decorative panels.

**Key Characteristics:**

- **Data-first density:** compact rows, small type, shared alignment grid across the archive tree, ticket table and evidence table.
- **One accent:** gold reserved for actions, focus, source-line hits and the current selection — never for large fills.
- **Hairline structure:** 1px subtle borders and tonal layering separate regions instead of heavy shadows.
- **Verbatim evidence:** source lines are printed as captured, including masked card numbers and parenthesized reversals.
- **Stable dual theme:** dark and light are both first-class; every token has a value in each.

## Colors

The palette is a near-monochrome graphite field with one warm gold accent and three restrained semantic signals. Dark is the canonical theme; the light theme remaps the same roles, including darker accent ink and deeper semantic hues so text stays legible on white.

### Primary

- **Signal Gold** (`#f0d060`, light `#c8962e`): the only accent. Primary buttons, focus outlines, links, the brand mark, carets and source-line highlights.
- **Gold Ink** (`#f0d060`, light `#8c5418`): accent-tinted text on surfaces — bank mnemonics, key values, line numbers. In light mode this is a dark amber for contrast, not the brighter accent.
- **Gold Glow** (`rgba(240, 208, 96, 0.15)`, light `rgba(200, 150, 46, 0.12)`): selection backgrounds, input focus rings, primary-row tints.
- **Match Highlight** (`rgba(215, 168, 74, 0.32)` / strong `0.35`, light `rgba(200, 150, 46, 0.26)` / `0.32`): behind matched digits in viewer lines and proof marks. Tokenized so both themes stay coherent.

### Neutral

- **Console Canvas** (`#0b0b12`, light `#f5f5f8`): page ground.
- **Panel Surface** (`#11111c`, light `#ffffff`): header and secondary chrome.
- **Raised Surface** (`#1a1a2e`, light `#eaeaef`): filters, cards, table headers; hover `#22223a` / `#dddde5`.
- **Primary Ink** (`#e8e8f0`, light `#1a1a22`), **Secondary Ink** (`#8888a0`, light `#555570`), **Muted Ink** (`#9494ae`, light `#5f5f79`): three levels of text emphasis.

### Semantic

- **Verified Green** (`#5a9a4a`, light `#356d28`), **Review Amber** (`#e0a040`, light `#8c5418`), **Error Red** (`#e05060`, light `#b02838`), each paired with a 10–12% tint background.

### Named Rules

**The Accent-Glow Rule.** Gold never paints a large field. It appears as a 2px focus ring, a 15% selection wash, or a highlight behind the exact matched text. If an accent covers a whole card, the card is wrong.

**The Muted-Label Rule.** Labels, timestamps and counts use Muted Ink, never a neutral gray introduced ad hoc. On a tinted surface, secondary text is tinted from that surface's own hue.

**The Match Highlight Rule.** Every generated `<mark>` in the ticket detail uses Match Highlight (`--accent-highlight-strong`) with Primary Ink, never the browser's default yellow.

## Typography

Inter carries the interface; a mono stack (`Roboto Mono`, `JetBrains Mono`, `Fira Code`, `Consolas`) carries report text, card/account numbers, trace values and hashes, with self-hosted `Roboto Mono` set explicitly on the ticket table's Amount and Trace cells. This is a functional distinction, not decoration — data that must be read digit by digit is monospace.

### Hierarchy

- **Display** (Inter, 1.1rem, 700): page title, e.g. `Processed Tickets`.
- **Headline** (Inter, 0.95rem, 700, -0.02em): dialog titles and the brand mark.
- **Title** (Inter, 0.85rem, 600): section and empty-state titles.
- **Body** (Inter, 0.78rem): proof lines, status messages, general copy.
- **Subtitle** (Inter, 0.72rem): page description, card headers, evidence summaries.
- **Control** (Inter, 0.68rem, 600): buttons, fields, table cells, status messages.
- **Label** (Inter, 0.6rem, 700, 0.08em tracking, uppercase): table headers and detail-tile labels; the compact data density depends on this size.
- **Micro** (Inter, 0.56rem, 600): inline badges, reversal tags, line annotations.
- **Mono** (0.78rem viewer, 0.62–0.68rem in dense tables): raw report lines, evidence tables, hashes.

Tabular numerals are used wherever numbers are compared (counts, zoom level, line numbers). Body measure is deliberately not constrained to a reading width — these are tables and consoles, not prose.

## Layout

The app shell is a 52px header over a full-height flex workspace. The dashboard is a three-pane split: 300px sidebar (min 240px, collapsible to 28px), an optional 300px contents pane, and a flexible viewer with tab bar, find bar and split-panel body. The ticket page is a single scrollable pane with 20px 24px 32px padding, a wrapping action row, filter strip, hint line and a horizontally scrollable table.

Spacing is a 4/6/8/10/12/14/16/20/24px rhythm expressed inline rather than through spacing tokens. Related fields sit 4–6px apart; groups are separated by 10–16px; major regions by 20px or a hairline divider. Prefer more space above a heading than below it.

There are exactly two breakpoints today: at **900px** the scroll hint appears and the ticket table gets a 760px minimum width; at **700px** the page header stacks, actions and search go full width, and header chrome is reduced. No other responsive behavior exists.

## Elevation & Depth

Depth comes from tonal layering — canvas, panel, raised surface — not from large shadows. Shadows are used only where a surface genuinely floats above the page.

**Shadow Vocabulary:**

- `0 1px 3px` with 30% black (8% in light): subtle raised controls.
- `0 4px 20px` with 40% black (10% in light): popovers and dialogs.
- `0 8px 40px` with 50% black (12% in light): toasts and the splash layer.

Focus is always `outline: 2px solid var(--accent)` with `outline-offset: 1px`; hover never removes it. There are no hard offset shadows and no zero-offset colored halos standing in for structure.

## Shapes

Corners are gentle: 6px for controls and small cards, 10px for panels and dialogs, 16px for large surfaces. Status badges and the theme toggle are pills (20px / 999px). Borders are 1px hairlines (`--border-subtle`, `--border-medium`, `--border-accent`) and tinted insets; matched report lines and source previews use a 3px accent leading edge by convention. Clip paths, masks and decorative geometric cutouts are not part of this system.

## Components

### Buttons

Compact, square-ish with 6px corners and 7px 13px padding; 0.68rem semibold. Primary is Signal Gold with canvas ink; ghost is transparent with a hairline accent border. Hover lifts to surface-hover or a slight brightness change, active is a subtle scale-down, disabled is 50% opacity with a default cursor. Focus-visible gets the 2px gold ring. Native `<button>` elements are used for every action, including sortable table headers and day dividers.

### Badges and chips

Pills with 2px 7px padding and 0.6rem bold text. Status badges carry semantic color on their matching 10–12% tint background and always include a word; the **Processed** badge uses Verified Green on `--success-bg` with a hairline border. Bank mnemonics use Gold Ink on a hairline accent border; BIN chips use a blue tint with the BIN code in Gold Ink.

### Inputs and filters

Text and date fields use canvas ground, a hairline accent border, 6px corners, 5px 8px padding and a monospace value for identifiers. Focus swaps the border to gold and adds a 3px glow ring. Every field has an explicit `for`/`id` label; grouped date-basis buttons use `role="group"` and set both the From/To filter basis and the matching table sort.

### Tables

The ticket table and evidence table share left-aligned 0.6rem uppercase headers on a raised surface, 7px 9px / 5px 8px cell padding, hairline row dividers and tabular figures. Selected rows get the gold wash; the primary evidence row gets the same treatment. Sortable headers are real buttons that inherit the header's type and reveal a `▾`/`▴` indicator.

### Evidence cards

All detail cards — the ticket summary, matched row and each evidence file — share one elevated surface (`--bg-elevated`) with a 1px hairline border (`--border-subtle`), 10px corners and 14px 16px padding. Evidence cards render only when a ticket has evidence; a ticket with no matched transaction shows its failure reason inline in the Matched row section instead of an empty card. The evidence head carries the file name and source metadata; matched rows sit in a nested table; actions sit at the bottom right. A matched line is shown verbatim with its digits highlighted, and a hash line sits beneath it. Preview snippets show a gold-tinted hit row with a leading accent edge.

### Detail row and day divider

The selected ticket expands into a full-width detail row directly beneath it, with a labeled region for assistive tech; its row is marked by the gold wash and a 2px leading accent edge. Its header row holds `Ticket #`, followed by a quiet hairline chip with the full merchant name when supplied, then the `REVERSAL` / `Payable` / `Successful` classification chip and `Processed` chip and a muted subtitle carrying all review notes on the left; an accent-tinted `BSS overlay supplied` strip lists the actual overlay-supplied values (with an internal → BSS trace diff when they differ). On the same top row as `Ticket #` and its chips, pushed to the upper right edge, sit `Reopen in overlay` / `Mark processed`, the accented `Show overlay` button, and a `⋯` menu for `Show context` / `Hide context` and `Reprocess`; the subtitle and `BSS overlay supplied` strip stay below on the left. The `Matched row` title carries a clickable muted `file · line N` hint that scrolls to the source line; its nine tiles stay in one proportional row with compact short columns (Seq no through Tran code) and a 12px column gap so Date / Time, Account, Card, Tran amount and Tran fee all remain visible. When the ticket is processed, the `BSS overlay supplied` strip ends with a `View screenshot` button when a capture is attached (opening the full image in a dialog with `Open full size` and `Change screenshot` buttons), or an `Attach screenshot` button when none is attached (a wider dialog with a date/time sort toggle, POSDWD PNG list on the left, preview on the right, and an explicit `Attach screenshot` confirmation). Day dividers are full-width native buttons inside a single table cell, with a caret, a bold date label and a muted count set in a hairline pill. Both use the same ink scale as the rest of the console. The Remarks column badges `REVERSAL` (error red), `Payable` (gold) and `Successful` (success green) with full-strength borders matching their ink. The table pins the chevron, `#`, Remarks (240px) and `⋯` columns to fixed widths while only the data columns absorb wide-screen slack, so the ~113px space between the Remarks badges and `⋯` stays constant at every viewport. When a row has a merchant name, hovering (or focusing within) the row fades a hairline gold pill 8px right of those badges into that space, with the first word of that name (or first two words when it starts with `RB`), capped at 120px with ellipsis and the full name in `title`; the pill is absolutely positioned so no column width, padding, or display changes and no other row moves, and `⋯` stays above it and clickable if a 120px pill reaches it. Reduced motion drops the slide to an opacity-only fade.

### Dialogs

A transparent backdrop plus a centered 10px-corner panel on `bg-elevated`, hairline accent border and the large shadow. Titles are Headline size; fields are a two-column grid; busy state shows a spinner with explicit progress copy. Escape/close and Cancel are always available; actions are right-aligned.

### Theme toggle

A 36×28px pill in the header that swaps between dark and light. It has a hover border change and a subtle scale response; the choice persists to localStorage.

### BSS Compare Strip

A compact hairline-separated row on the Compare page exposing Date (From/To, `MM/dd/yyyy`), Card, Account and Trace as monospace values with per-field Copy buttons, plus the **Mark processed** action. Missing values show `—` with their copy buttons disabled; feedback is an inline "Copied" label. Ticket details use the overlay action in their header instead of this strip.

### Email review

`/new-email-review` uses the same console surface, hairline dividers, `.tk-btn` actions, `.tk-badge` chips and `--bg-secondary` plain-text body panel. Queue tabs and the selected list item use the gold wash/full hairline border (never a side-tab stripe); attached image thumbnails and the full-size dialog use `--bg-surface` with `--border-subtle`. Editable ticket fields share the input style and mono stack for identifiers. The reply-to-sender dialog on `/tickets` reuses the standard dialog with a full-width editable textarea (`tk-reply-body`) and explicit Send/Cancel actions.

## Do's and Don'ts

### Do:

- **Do** keep every color in frontmatter tokens; light-theme overrides belong in `[data-theme="light"]` with the same role names.
- **Do** use the mono stack for card numbers, accounts, traces, hashes and report text.
- **Do** print masked cards and parenthesized reversals exactly as captured.
- **Do** keep all status labels as words plus color, with a 2px gold focus ring on every interactive element.
- **Do** use native `<button>` elements for clicks, including table headers and day dividers.
- **Do** keep the two existing breakpoints and the 760px table minimum; they are the whole responsive system today.
- **Do** slow spinners under `prefers-reduced-motion` rather than removing feedback.
- **Do** suppress the browser's default focus box on programmatically focused page headings; keep the 2px gold ring on interactive controls.
- **Do** keep every detail card on the shared `--bg-elevated` / `--border-subtle` surface; reserve accent borders for row separators.

### Don't:

- **Don't** introduce new responsive behavior, carousels, or stacked-card replacements for the tables — this is a dense console, not a mobile-first site.
- **Don't** use decorative `rgba()` literals for accent highlights; use `--accent-highlight` / `--accent-highlight-strong` and the review-note tokens.
- **Don't** fill large surfaces with gold; reserve it for actions, focus and evidence.
- **Don't** replace hairline borders with heavy shadows or hard offset shadows.
- **Don't** add kicker labels, section numbering, gradient text, glass blur as decoration, or emoji-as-icons.
- **Don't** change factual copy (`Verified`, `Not found`, `Advised Bank`, column meanings) without checking the workflow contract in `README.md`.
