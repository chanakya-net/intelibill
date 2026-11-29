# P07-08 · Accessible, localized billing navigation

The licensing journeys that P07 delivered must stay usable in every shipped locale, with the keyboard only and on narrow screens. Deadlines must name their zone without ambiguity. Shop staff see operational access status, never prices or payment details.

Shipped locales in both web apps: `en-IN`, `hi-IN`, `kn-IN`, `ml-IN`, `mr-IN`, `te-IN`, `bn-IN`, `ta-IN`, `gu-IN`.

## Behaviour

| Journey | Observable behaviour |
| --- | --- |
| Shop navigation (merchant) | Every shop role sees a localized **Shop access status** destination for the active shop at `/billing/status`, in the desktop sidebar and the mobile drawer. There is no destination without an active shop. The person-scoped **Billing accounts** profile entry is unchanged. Billing routes stay lazy: `billing` uses `loadChildren`, and the status and checkout pages use `loadComponent`. |
| Mobile drawer (merchant) | After any completed navigation, including a destination opened by keyboard (Enter on a PanelMenu header follows its router link without a menu command), the modal drawer closes and focus returns to its trigger. |
| Exact deadlines (both apps) | Paid-through, grace end, next deadline and next period end show seconds and every recorded sub-second digit, in the selected language, written in that locale's numbering system. `<time datetime>` carries the exact source value. The browser's own zone is irrelevant. `2028-02-29T18:30:00.123456Z` is shown as 1 March 2028, `00:00:00.123456 IST`. A missing value says *Not recorded* or *None*. An unparseable value never throws and is never rendered as a date. The page also states the billing zone, `Asia/Kolkata (IST, UTC+05:30)`. |
| Provider language | One active language comes from Transloco. `<html lang>`, the shell, the overview selector and every page selector follow a change made anywhere, without another read. Timeline, access attention and notification preview times use that language for UTC and IST. |
| Provider shell | Labels, group headings, drawer controls, the session summary and the overview are translated. Below 960px a closed drawer is `inert`, so its links leave the Tab order. Opening the drawer moves focus to its close button. While open, the drawer is a modal dialog: the page behind it is inert, Tab and Shift+Tab wrap inside it, and Escape, the close button or the backdrop close it and return focus to the toggle. Resizing to desktop closes the drawer and restores the sidebar. A route change focuses the destination's `h1` (or the labelled content region). Links follow the current grants, and pages still check their own capability. |
| Overview (provider) | The overview offers the console language and the attention queues and money report that the session's grants allow. |
| Finance triage | The invoice issuance target (`[d.]hh:mm:ss[.fffffff]`) is shown as localized elapsed units through `Intl.NumberFormat` units and `Intl.ListFormat` (`1 day`; `1 day, 2 hours, 3 minutes, 4.5 seconds`), never a calendar date. Zero is *immediately*. A negative, malformed or missing configured value is shown as *invalid*, so no target is implied. |
| Attention queues | A `role="status"` line reports *Showing N of M items*. Failures (`denied`, `session`, `invalid`, `unavailable`, `restart`) remain separate alerts. After More, focus moves to the first new row, so it stays predictable when the button disappears on the final page. Each action link is described by its row (kind and order, or account and shop IDs). The link's accessible name is unchanged. |
| Payment confirmations (merchant) | One status line reports loading, *N verified payment confirmations shown*, an empty list, or *Download of payment confirmation REF started*. A failed list and a failed download are different alerts. A failed download never reports that it started. Each download button's accessible name includes its confirmation reference. Online and Manual are localized. Focus returns to the control that started the action, or to the first new receipt after More. Answers from a retired account, order or shop scope are dropped, as before. |

## Reproduction before the implementation

Base `65de2aa6a9430fabd6586e825863caa7b0d4711e`. Each behaviour test was added first and run with the fast targeted command.

- `shell-menu.service.spec.ts`: 4 failed, 7 passed. No `shell.shopStatus` item existed for Owner, Manager or Staff.
- `subscription-status-page.component.spec.ts`: 3 failed, 31 passed. The Hindi paid deadline rendered `1 मार्च 2028, 00:00 IST` instead of `1 मार्च 2028, 00:00:00.123456 IST`. Bengali appended no fraction. An unparseable deadline threw `RangeError: Invalid time value`.
- `notification-preview.component.spec.ts`: 1 failed. After an external switch to `hi-IN`, the UTC due time stayed `29 Feb 2028, 18:30:00.123456 UTC`, because the formatter was pinned to `en-GB`.
- `app.navigation.spec.ts`, `landing-page.component.spec.ts` and the finance duration cases failed at compilation, because the `console.*` and `financeAttention.policyImmediate` dictionary keys did not exist. The finance and release specs previously asserted the raw `1.00:00:00`.
- `payment-confirmation-links.component.spec.ts`: 2 failed. There was no status line, list and download failures shared one message, and Online and Manual were raw enum text.
- `mobile-nav.component.spec.ts`: 1 failed. The drawer stayed open after a router navigation. The 320px browser matrix showed the same defect: Enter on the PanelMenu header navigated, but the focus trap kept every later Tab inside the drawer.

## Browser matrix

These tests use the real production bundles and the real nine dictionaries, with HTTP responses from contract-shaped routed fixtures (`finance-attention-v1`, `access-attention-v1`, `subscription-status-v1`, `shop-trading-authority-v1`, `license-notices-v1`). The browser zone is `America/New_York` and the browser locale is `en-US`. The language is selected in the application, from a cold context. Neither spec touches PostgreSQL or a live provider.

- **Admin** (`src/frontend/licensing/tests/release/p07-08-billing-navigation.spec.ts`): 9 locales × {320, 1440}px, 18 cases. Each case selects the language on the overview and checks `html[lang]` and the translated heading. Tab traverses from document entry to the drawer toggle (narrow) or the sidebar link (desktop). No focus stop lands inside the closed drawer. Enter opens the queue and focus lands on its `h1`. The finance page checks the localized `1 day` target, the result count, `datetime` and the UTC clock in the locale's own digits. Shift+Tab then reaches the access queue, which checks the count and the IST and UTC clocks. On narrow screens, Shift+Tab wraps inside the open drawer and Escape returns focus to the toggle. Every case checks `scrollWidth ≤ viewport`, zero mutations, zero console errors, and that only session and attention reads were made.
- **Merchant** (`src/frontend/intelibill/tests/ui-audit/release/p07-08-billing-navigation.spec.ts`): 9 locales × {320, 1440}px, 18 cases, Staff role. Each case starts cold at `/sales/new`. Tab reaches **Shop access status** (through the drawer trigger on narrow screens) and Enter opens it. On narrow screens the drawer closes and focus returns to its trigger. The first status read answers 503, so the unavailable alert shows its dictionary text. Tab then reaches **Check again**, and Enter loads the paid term. The deadline's `datetime`, localized day and clock with the `.123456` fraction, and the zone line are checked, and the deadline box stays inside the viewport. Staff privacy: no `₹`/`INR`, no price element, no confirmation controls, and zero `/api/billing/**` or checkout/payment/confirmation requests.
- The existing admin `finance-attention.spec.ts` and `billing-money-report.spec.ts` now wait for the open drawer's focused close button before using its links, and scope sidebar links to the `Console sections` navigation, because the overview links to the same queue.

## Integration boundary

The forced licensing PostgreSQL facts (P0209, P0701, P0704, P0706, P0707, P0311) and the opt-in browser facts (P0701 merchant notices, P0707 operator access attention) run unchanged on committed HEAD. They supply the real-database proof of authority, privacy, exact boundaries and receipt-cursor scope that the routed fixtures above do not claim.
