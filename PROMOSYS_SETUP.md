# PromoSys Trial v0.2 — setup guide

PromoSys is NEX ORDER DESK 2.9 upgraded into an online order management and production tracking system.
It is still the same WPF desktop app (same order sheets, Print, PDF, Flip …); what is new is a shared online
database, sign-in with access codes, the Order Progress dashboard, and separate Order Clerk / Marketing layouts.

```
 Marketing PC ──┐                                   ┌── Order Clerk PC
 Design PC ─────┤   PromoSys desktop app (Windows)  ├── Printing / Pressing PCs
 Prod. Manager ─┘                │                  └── Admin
                                 ▼
                Supabase (online): database + sign-in + file storage
                project "PromoSys Demo", region Mumbai (ap-south-1)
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
PromoSys release. It installs to *C:\Program Files\PromoSys Demo* with a "PromoSys Demo" shortcut.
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
2. **Order Clerk** → the order appears in *Incoming orders* (oldest on top). Open it, add order number (suggested),
   delivery date, order name, customer, customer number, check everything → **Approve** or **Decline** (with reason).
   The Order Clerk's own new sheets go into production when submitted, as before.
3. **Production** → Order Progress → each section clicks **✔ … done** on its orders; the order moves to the next section.
4. **Production Manager** → **✔ Order OK** when QC & Packing is done → the order is completed.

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

## 6. New in Trial v0.2 (Admin)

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

### 6.5 AI developer
**✨ AI** (Admin only) needs an Anthropic API key and a GitHub token (fine-grained, this repository: *Contents* and *Actions*
read & write). Both are stored encrypted for the Windows user on that PC only. Approved changes go to an `ai/…` branch and
are built + self-tested by GitHub Actions; **Keep & publish** merges and releases a new version (every PC is offered the
update), **Reject** deletes the branch, **Go back to this version** republishes an earlier release under a new number.
