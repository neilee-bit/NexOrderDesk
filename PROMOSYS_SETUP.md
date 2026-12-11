# PromoSys v0.4 — setup guide

PromoSys is NEX ORDER DESK 2.9 upgraded into an online order management and production tracking system.
It is still the same WPF desktop app (same order sheets, Print, PDF, Flip …); what is new is a shared online
database, sign-in with access codes, the Order Progress dashboard, and separate Order Clerk / Marketing layouts.

```
 Marketing PC ──┐                                   ┌── Order Clerk PC
 Design PC ─────┤   PromoSys desktop app (Windows)  ├── Printing / Pressing PCs
 Prod. Manager ─┘                │                  └── Admin
                                 ▼
                Supabase (online): database + sign-in (light data only)
                project "PromoSys Demo", region Mumbai (ap-south-1)
                                 +
        PromoSys Server (old office PC, LAN): PDFs, pictures, attachments,
        order archive, nightly backups  -> see server/SERVER_SETUP.md
```

## 1. One-time setup

### 1.1 Where PromoSys lives on GitHub
PromoSys is in the **same repository as NEX ORDER DESK** (`neilee-bit/NexOrderDesk`), on the branch **`promosys`**,
built on top of NEX ORDER DESK 2.9.3.

- NEX ORDER DESK keeps its tags (`v2.9.3` …) and stays the repository's **latest** release, so the installed
  NEX ORDER DESK PCs keep updating normally and never see PromoSys.
- PromoSys has its own tags (`promosys-v0.1.0`, `promosys-v0.1.1` …) and is always published as a **pre-release**.
  The PromoSys app and its one-click setup only look at `promosys-v…` releases.
- Every push to the `promosys` branch runs the *Test build* (build, install on a clean Windows PC, start, self-test).

### 1.2 Releasing a new PromoSys version
1. Change `<Version>` in `Directory.Build.props` (e.g. 0.1.1) and add `release-notes/v0.1.1.md`.
2. Push to `promosys`, then tag: `git tag promosys-v0.1.1 && git push origin promosys-v0.1.1`
   (or GitHub → Actions → Release → Run workflow, tag `promosys-v0.1.1`, branch `promosys`).
3. The workflow makes a **draft pre-release**; open it on GitHub and press **Publish release**.

Install on each PC with `PromoSys_Setup.exe` (downloads the right installer) or `PromoSys_Setup_Offline.exe` from the
PromoSys release. It installs to *C:\Program Files\PromoSys* with a "PromoSys" shortcut (PCs updated from 0.1 / 0.2 keep their folder).
NEX ORDER DESK stays installed.

### 1.3 First sign-in (Admin) and users
1. Start PromoSys and sign in with the **Admin access code** (given to you separately - keep it private).
2. Top right → **Admin** → **+ New user** for every person:
   - choose the **department**, press **Apply department defaults**, adjust if needed, **Create user + access code**;
   - the code is shown **once** - copy it and give it to the user. Lost codes: select the user → **New access code**.
3. To block someone, untick **Active** (their history stays). New departments: *Add a department* (bottom left).

## 2. Who sees what (department defaults - Admin can change every tick)

| Department | Order Progress | Order Sheets | Can mark as Done |
|---|---|---|---|
| Admin | ✓ | ✓ Order Clerk layout + switch | – (can undo the last section) |
| Order Clerk | ✓ | ✓ Order Clerk layout | Order Received (by approving) |
| Marketing | ✓ (view) | ✓ Marketing layout | – |
| Finance Checking | – | Finance Check tab (read-only) | FIN. OK / Reject |
| Design | ✓ | – | Design |
| Printing | ✓ | – | Printing (Sublimation Paper Printing) |
| Sublimation Pressing | ✓ | – | Sublimation Pressing (also closes Fabric Prep & Cutting) |
| Production Manager | ✓ | – | Fabric Prep & Cutting, Sewing & Bundling, QC & Packing, **final Order OK** |

The rules are enforced by the database, not only by the app: a Production Manager account can never hold other
sections, only the Production Manager can give the final approval, only the Order Clerk can approve or decline,
Marketing only sees its own orders, and prices / advance sheets are only visible to Marketing (owner),
the Order Clerk and Admin.

## 3. Daily flow
1. **Marketing** → Order Sheets → `+` → fill the sheet, **Price**, **Advance** (paste payment details, attach the
   receipt / PDF) → **Submit**. The order appears in *My orders* with its status.
2. **Finance Checking** (when a Finance user exists) → *Finance Check* tab → open the order, check price, advance and
   payment attachments → **FIN. OK** or **Reject** (reason goes back to Marketing).
3. **Order Clerk** → the order appears in *Incoming orders* (oldest on top). Open it, add order number (suggested),
   delivery date, order name, customer, customer number, check everything → **Approve** or **Decline** (with reason).
   The Order Clerk's own new sheets go into production when submitted, as before.
4. **Production** → Order Progress → each section clicks **✔ … done** on its orders; the order moves to the next section.
5. **Production Manager** → **✔ Order OK** when QC & Packing is done → the order is completed.

## 4. Online database (Supabase)
- Project **PromoSys Demo** (`lmbidqrjroapwfqyadem`), free plan, region ap-south-1.
- Address and public key: `Directory.Build.props` (`CloudUrl`, `CloudKey`). The public key is meant to be in the app;
  all data is protected by row level security.
- Database structure, permissions and workflow rules: `cloud/supabase/migrations/0001_promosys_init.sql`.
  User / access-code management: `cloud/supabase/functions/admin-users`.
- **Future updates without losing data:** add new migration files (`0002_….sql`) that only add tables / columns;
  never edit or drop existing ones. The app reads older sheet data (sheet format version `v` in the JSON).
- Free plan note: Supabase pauses a free project after about a week with no use. Open the Supabase dashboard and
  press *Restore* if that happens; data is kept. Upgrade to a paid plan before production use.

## 5. If something goes wrong
- *"No connection to the PromoSys server"* - internet down; Order Clerk PCs can choose *Work offline*.
- *"This access code is not valid"* - typo or the code was renewed; Admin → New access code.
- Errors are logged to `%LocalAppData%\PromoSys\error_log.txt`.

## 6. New in Demo v0.2 (Admin)

### 6.1 Database upgrade (once)
Apply `cloud/supabase/migrations/0003_trial_v02.sql` to the Supabase project before installing 0.2 on the PCs. It only adds
(columns, tables, functions); every v0.1 order, history entry and PDF stays. Order Clerks and Admins automatically get
access to Approved, Declined and History.

### 6.2 Company server (shared folder)
1. On the server PC, make a folder (e.g. `D:\PromoSys`) and share it with read/write for the office users.
2. In PromoSys: **Admin → Company server & backups** → choose *Company server*, enter the network path with the server's IP
   (`\\192.168.1.20\PromoSys`), press **Test**, then **Save for every PC**.
3. From then on PDFs, sheet pictures and attachments are written to `files\…` in that folder; order records to
   `archive\yyyy-MM\…` (searchable history); a daily backup of the online data to `backups\` (60 kept).
4. Old NEX ORDER DESK PDFs: **Import old order PDFs…** (they appear under Approved / Declined → History).

Only order details, approvals and progress stay online, which keeps the free Supabase plan light. A PC that cannot reach the
server (e.g. working from home) saves its files online instead, so no work is lost.

### 6.3 Default options for every section
Set up the option lists and order types on the Admin PC, then **Admin → Default options → Publish**. Every PC applies the new
version within a minute (order data and order numbers are never changed).

### 6.4 Workflows and permissions
- **Admin → Workflows:** T-Shirt / Jacket (8 sections), Cut and Print, Print and Press are ready. Tick / reorder sections, set
  which section's Done completes the order, and which order types use it. New sections can be added.
- **Admin → Users:** Approved / Declined / History access, *Section leader* (manages the own department via **My team**),
  and any section - including **Final Approval** - can be given to anyone.

## 7. New in v0.3 (Admin)

### 7.1 Database upgrade
`cloud/supabase/migrations/0004_v03.sql` (already applied to "PromoSys Demo"). It adds the Finance Checking department,
FIN. OK fields, the DTF workflow, Admin delete, usage and archive functions, and profile pictures. Nothing is removed.

### 7.2 Finance Checking
Admin → Users → create the finance person with department **Finance Checking** (tick *Finance Checking*). From then on every
order Marketing submits waits for FIN. OK before the Order Clerk sees it. Untick / deactivate all finance users to switch
the step off again (orders then go straight to the Order Clerk, as in 0.2).

### 7.3 PromoSys Server (old computer)
Download `PromoSys_Server_<version>.zip` from the release and follow `server/SERVER_SETUP.md` (copy the folder to the old PC,
double-click `Install.cmd`, note the address and key it prints). Data goes to `D:\PromoSysData`, one folder per order
(`Orders\yyyy-MM\number - customer - order name - coordinator`), and the PC is set to stay on (power plan, no Shut down,
Wake-on-LAN, watchdog). Then **Admin → Company server & backups → PromoSys Server**:
enter the address (e.g. `192.168.1.20`) and key → **Test** → **Save for every PC**. Afterwards:
- **Name order folders** - gives every existing order its readable folder on the server (run once after connecting);
- **Move online files to the server** - moves existing PDFs and attachments off Supabase;
- **Archive finished orders older than N months** - their sheets go to the server; they stay searchable in Order Progress.
- Usage of the online plan is shown there; keep it under 500 MB (warning at 400 MB, red at 700 MB).

### 7.4 Deleting orders
Right-click an order anywhere (Admin only) → **Delete order…** → Yes → type DELETE. Removes the order, progress, history,
PDFs and attachments online and on the server.

### 7.5 Sections from the printing method
When the Order Clerk approves, the sections are chosen from the ticked printing methods: Sublimation = all sections;
DTF = Design, no Paper Printing / Pressing; anything else = no Design / Paper Printing / Pressing. The approve window shows
the sections that will be used (no printing method ticked = the workflow is kept as it is).

## 8. New in v0.4

- Database upgrade `cloud/supabase/migrations/0005_v04.sql` (only adds: PAYS prices, payments, customers, order-number guard).
- **PAYS**: Marketing enters a unit price per size group; quantities always come from the size table (the server recalculates
  the total when quantities change). The old price box is gone; older orders keep their price text.
- **Payments**: added from PAYS → Payments (or Payment Management). Each payment gets its own number; ADV / FULL is chosen
  automatically (FULL when it covers the balance). Only Finance verifies payments; FIN. OK on an order also verifies the advance
  payments that came with it. When verified payments reach the total the order becomes FULL PAYMENT COMPLETED.
- **Customers**: Admin → Customers to correct or delete; anyone at Marketing, the Order Clerk or Finance can register a new one
  from the customer box.
- **Order numbers**: the Order Clerk gets the next free number in the last used format (SUGGESTED); the database refuses a
  number that another approved order already has.

## 9. New in v0.5

- Database upgrade `cloud/supabase/migrations/0006_v05.sql` (only adds: quotations, invoice numbers, customer addresses,
  the AI agent key store; Marketing orders always go to Finance first; duplicate document rows removed).
- Server function `cloud/supabase/functions/quote-agent` (the AI quotation assistant). Deploy it once:
  `supabase functions deploy quote-agent` (only signed-in staff can use it; it checks their account too).
- **Letterheads** (Admin → Quotations): pick Pro or Iro, upload the letterhead as a PDF (page 1 is used) or a picture,
  drag on the page where the quotation is written, enter the payment details and where they go, then Save letterheads.
- **AI assistant** (Admin → Quotations): provider URL (default `https://api.experientiallabs.ai/v1`), model (Load models),
  API key (Save key - kept on the server only), and the price list / terms text the assistant uses. Test, then Save.
- **Home links**: Home → Edit links (Admin), one per line `Name | https://address`.
- **Invoice No.** on payments follows the last used number; the first one is typed once (e.g. `INV-1001`).

## 10. New in v0.6

- Database upgrade `cloud/supabase/migrations/0007_v06.sql` (only adds: Owners department, tasks, section notes,
  income reports, assistant memory, one API key per AI provider, the quotation letter fields).
- Server function `quote-agent` updated (OpenRouter / Groq / any OpenAI-compatible URL, memory, Sinhala and Singlish):
  `supabase functions deploy quote-agent`.
- **Owners**: Admin → Users → department **Owners**. Owners see everything except the Admin parts and stay signed in;
  everyone else (except the Admin) is signed out after 12 hours.
- **AI assistant** (Admin → Quotations): pick the provider, Save key, **Load models**, tick the models everyone may use
  (Free only shows the free ones) and pick the default model, then Save assistant settings. Keys stay on the server.
- **Account Details** on quotations: the letterhead's payment text, one `Key: value` per line
  (e.g. `Acc Name: IRO Holdings`, `Acc No: …`, `Bank: …`, `Branch: …`).
- **Day / night**: My profile → Night mode (order sheets always stay white).

## 11. New in v0.6.1

- Database upgrade `cloud/supabase/migrations/0008_v061.sql` (already applied to "PromoSys Demo"): declined orders are left out
  of the customer's history, invoice numbers are given by the server, `orders.print_methods` for the sublimation sections.
- Server function `quote-agent` updated (the AI line of the day): `supabase functions deploy quote-agent` (already deployed).
- **Invoice numbers**: Finance types the first invoice number once (Pays → Payments → Invoice no.); after that every payment gets
  the next number automatically. Only Finance, the Owners and the Admin can type or change a number.
- **WhatsApp Web** (testing): Admin → Company server & backups → Testing features → tick **WhatsApp Web inside PromoSys**.
  It appears under Dashboard on every PC within a minute. Each person links their own WhatsApp with the QR code;
  the login is kept per person on each PC (`%LocalAppData%\PromoSys\WhatsApp`). **Unlink on this PC** removes it.
- **Animations**: My profile → Animations (Off / Subtle / Full), per PC.

## 12. New in v0.6.2

- No database or server function changes.
- **Animation style for everyone**: Admin → Company server & backups → Animations (Simple, Flow or Showcase). Each PC picks it up
  within a minute; people can switch animations off for themselves in My profile.
- **WhatsApp** fills the panel; log out of WhatsApp from its own menu (⋮ → Log out). F5 reloads it.

## 13. New in v0.6.3

- Database upgrade `cloud/supabase/migrations/0009_v063.sql` (already applied to "PromoSys Demo"): the section
  **In Embroidery** (between Fabric & Cutting and Sewing & Bundling, only for orders with an embroidery printing method),
  the workflow "T-Shirt / Jacket" renamed **GMT**. People who could mark Fabric & Cutting or Sewing done can also mark
  In Embroidery done; change it per person in Admin → Users.

## 14. New in v0.6.4

- No database change.
- **Lite mode** is on for every PC by default (My profile → Lite mode). Turn it off only on fast PCs.
- **WhatsApp in a browser** (optional, per person): My profile → WhatsApp opens in → Edge / Chrome / Brave. The browser gets its own
  PromoSys profile per person (`%LocalAppData%\PromoSys\WhatsApp\<user>\<browser>`), so it is linked once with the QR code like the
  built-in one. Automatic (inside PromoSys) stays the recommended choice.

## 15. New in v0.6.5

- Database: run `cloud/supabase/migrations/0010_v065.sql` (already applied on the PromoSys Demo project). It sends orders the Order
  Clerk adds to Finance (`finance_status = pending`), lets Finance check approved orders, save prices (`save_pricing`), add items
  (`item1`..`item30` price lines with their own quantity) and add payments with pay slips (storage policy for Finance), and lists
  every unpaid submitted / approved order in Payments. Orders approved before this version are **not** sent to Finance.
- Close (X) hides PromoSys to the tray; Quit PromoSys in the tray menu ends it. One PromoSys per Windows user.
- Desktop notification settings are per Windows user on each PC (`%LocalAppData%\PromoSys\ui.json`: NotifyEnabled, NotifyCorner,
  NotifyMax, NotifySeconds). They are PromoSys's own cards (so the corner and count can be chosen), not Windows Action Center toasts.
- The app now declares per-monitor DPI awareness (`app.manifest`).
- Customer invoices: `cloud/supabase/migrations/0011_customer_invoices.sql` (applied). Table `customer_invoices` holds the
  billing-system invoices (Customer History Report, 1,276 invoices 000000002-000001277, imported 07 Dec 2026) linked to the
  registered customers; read by the Admin, Owners and Finance only. Shown in Customers → Invoices (billing system).
- Company server copy: the daily online-data backup (`backups\promosys-yyyy-MM-dd.json`) now includes `customers` and
  `customer_invoices`, and the first Admin / Owner / Finance PC each day writes `backups\customers.json` (all customers with
  their invoices). The server's nightly backup copies both to the second disk.

## 16. New in v0.6.6 - billing-system reports in Customers

- Database: run `cloud/supabase/migrations/0012_billing_import.sql` (after 0011). It adds `import_billing_report` (Admin / Owners /
  Finance; updates customers and `customer_invoices` from a report PDF read in the app, in one transaction) and the log
  `billing_imports`.
- Customers → Customer History / Total Outstanding show `customer_invoices` like the billing system's printed reports; Update from
  PDF reads a *Customer History Report* or *Total Outstanding Report* PDF (pdfium text with positions, columns found from the
  headings). The History report brings phones, deductions / additions and final amounts; the Outstanding report brings product line,
  invoice date and due date - each keeps what only the other has.
- The company server copy `backups\customers.json` is written daily and right after each update from PDF.

## 17. New in v0.6.7 - payments

- Database: run `cloud/supabase/migrations/0013_v067.sql`. `next_invoice_no()` continues from the last invoice number used on a payment
  **or** in the billing-system invoices (`customer_invoices`, e.g. 000001277 → 000001278), keeps the 9-digit style and skips numbers
  already used in either place. `add_payment` already gives this number when the person may not type one.
- Finance can add payments (with slips) in the Payments window; with "I checked this payment" the app verifies it right after adding
  (`review_payment`). Verify / reject are icon buttons on the rows and in Payment Management → To Verify.

## 18. New in v0.6.8 - Finance deletes payments

- Database: run `cloud/supabase/migrations/0014_v068.sql`. `delete_payment` allows Finance (`can_finance()`: Finance Checking and the
  Admin) to delete any payment, also a verified one; the person who added it still may while it is pending or rejected. The order
  history gets "Payment #… deleted by …" (sent to the person who added it). Storage policy `storage_payment_slip_delete` lets Finance
  remove slip files under `…/payments/…` and everyone the files they uploaded themselves.


## 19. New in v0.6.9 - payment terms, samples, Finance tools, designers

- Database: run `cloud/supabase/migrations/0015_v069.sql`, then `0016_v069_designers.sql`.
- `0015`: payment terms per customer (`customers.pay_terms` advance / credit, `credit_days`, `credit_limit`) and per order
  (`order_finance.terms`: '' = as the customer, advance, credit = pay after the job, sample). Payments may be of kind `sample`
  (Rs 0 allowed only for a sample; "Auto" makes a payment of Rs 1.00 or less a sample; no invoice number for Rs 0).
  New functions: `update_payment` (Finance / Admin; the person who added it while pending), `set_order_terms`, `set_customer_terms`,
  `receive_invoice_payment`, `edit_invoice` (with the `invoice_changes` log), `finance_update_order` (Finance edits an order sheet,
  the order number stays). `payment_orders` has the views pending, credit (with due date and overdue), samples, completed.
- **The billing system stays the master:** the next *Update from PDF* overwrites invoices received or corrected in PromoSys;
  the change log (`invoice_changes`) is kept.
- `0016`: `orders.designer`, company setting `designers` (default Isuru, Nadeeja, From the customer), `set_order_designer` and
  `add_designer` for the Admin, the Owners, the Order Clerk and the Design section (department or design stage permission).

## 20. New in v0.6.10 - Finance first, cloud copies, Finance customer number

- Database: run `cloud/supabase/migrations/0017_v0610.sql`, and deploy the updated `cloud/supabase/functions/quote-agent`.
- **Finance first** (company setting `finance_first`, `{"Enabled": true}` after the update): an order the Order Clerk approves
  while its Finance check is pending gets `orders.finance_hold = true` - not printed, not in Active orders / Order Progress,
  and `stage_events` refuses every section except "order received". FIN. OK (`finance_review`) clears the hold and notifies the
  Order Clerk (`order_events.kind = 'finance_released'`). `set_finance_first(p_on)` (Admin) switches it; off releases waiting orders.
  A rejected order the Order Clerk corrects goes back to `pending`.
- New sublimation orders (print method "sublimation", Cut & Print / Print & Press workflows, or a sublimation pressing section)
  notify every active user of the Printing and Design sections (`kind = 'new_sublimation'`).
- `finance_set_customer_number(p_order, p_number)`: Finance / Admin add or correct the customer's phone number.
- **Cloud copies**: files saved on the company server in `sheet-assets` (pictures) and `attachments` (slips) also get a small
  copy online under `mirror/<same path>` (pictures 640 px JPEG 60, slips 1400 px JPEG 70, PDF slips up to 1.5 MB). PCs that
  cannot reach the server read it. `mirror_expired()` gives the first PC each day the copies older than 90 days to delete
  (storage policy `storage_mirror_delete`).

## 21. New in v0.6.11 - order numbers, KIDS (L/S), Finance list, notifications

- Database: run `cloud/supabase/migrations/0018_v0611.sql`.
- **One order number per order**: `approve_order` and `update_approved_order` refuse a number that another sent or approved
  order already has (compared without case / spaces) with "Order number N is already used - it was used before for this order:
  name (customer)". `order_number_owner(p_number, p_except)` tells the app which order has a number, so the Order Clerk is asked
  for another number (the next free one is filled in) before the order is approved or submitted.
- `save_pricing` accepts the new `kidsLong` size group (KIDS (L/S) on the PAYS side). The sheet JSON gets `sizes.kidsLong` and
  `includeKidsLong`.
- Notifications use the sound built into PromoSys (copied once to `%LocalAppData%\PromoSys\notify.mp3`); each user can switch it
  off in My profile → Notifications.
- View / Sort choices of Finance Checking, Order Progress and Payment Management are remembered per PC (`ui.json`).

## 22. New in v0.6.12 - Tasks board

- Database: run `cloud/supabase/migrations/0019_v0612.sql`.
- `tasks` gets `status` (todo, in_progress, checking, done), `priority`, `category`, `assigned_to` / `assigned_name`,
  `needs_approval`, `approved_by_name` / `approved_at`, `position` (order inside a column), `updated_at`, `comment_count`.
  A trigger keeps the old `done` / `important` columns in step, so older PCs keep working.
- `task_activity` holds comments and the history (created, moved, edited, assigned, approved, sent_back); readable when the
  task is.
- RPCs: `save_task(p)` (new or edit - writer or manager), `move_task(p_id, p_status, p_position, p_expected)` (assignee, writer,
  the section, managers; a task that needs approval goes to Done only by a manager or the writer; `p_expected` refuses a card
  someone else moved meanwhile), `add_task_comment`, `delete_task` (writer or manager), `task_people()`.
- Managers = Admin, Owners department, section leaders.

## 23. New in v0.6.13 - Build Brain

- Database: run `cloud/supabase/migrations/0020_v0613.sql`.
- `bb_config` (one row) holds the Build Brain settings as JSON; only the Admin saves them (`bb_save_config(p_config, p_version)`,
  refused when someone saved meanwhile). Empty = the app's starting values.
- `bb_orders(p_history_days)` returns the approved orders not completed plus the ones completed in the last days (their stage
  times are the history), with the workload parts of the sheet (sizes, flag sizes, jacket / bottom details) and the time of each
  stage event. It runs with the caller's rights (row level security).
- The app plans on each PC (Core/BuildBrain): no plan is stored, so it is never out of date - it is made again when Order
  Progress changes and when the settings change.
- Order sheets: the Edit button shows only for the Admin, the Order Clerk and the Marketing person who sent the order
  (`update_approved_order` already allows only the Order Clerk; Finance corrects with `finance_update_order`).
