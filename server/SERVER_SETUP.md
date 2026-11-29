# PromoSys Server — set up the company storage PC

PromoSys Server turns an old office PC into the company's storage server. It keeps:

- order PDFs, pictures on the order sheets and advance / payment attachments,
- the **order archive**: every approved order with its full sheet, searchable from every PromoSys PC
  (Order Progress search and Approved / Declined → History),
- daily backups of the online order data, and a nightly copy of everything to a second disk.

Supabase ("PromoSys Demo") then only carries light shared information: order details, customers, users, permissions,
progress and approvals. That keeps the free plan far below its 500 MB limit.

## 1. What you need

| | |
|---|---|
| PC | Any Windows 10 / 11 PC (64-bit) that can stay on during working hours. 4 GB RAM is plenty. |
| Disk | The data disk (for example `D:`) with free space for the files, and **a second disk or USB drive** for backups (`E:`). |
| Network | Connected to the office network by cable if possible. |
| Fixed address | In your router, reserve the PC's IP address (DHCP reservation), e.g. `192.168.1.20`, so it never changes. |

## 2. Install

1. Download `PromoSys_Server_0.3.0.zip` from the PromoSys release on GitHub and unzip it on the server PC
   (for example to `C:\PromoSysServerSetup`).
2. Open PowerShell **as Administrator** in that folder and run (change the drive letters to yours):

   ```powershell
   powershell -ExecutionPolicy Bypass -File install-server.ps1 -DataPath D:\PromoSysData -BackupPath E:\PromoSysBackup
   ```

   Or double-click `Install.cmd` to use the default folder `C:\PromoSysData` (no backup disk).

   Other options: `-Port 8765` (default), `-BackupHour 21` (nightly backup at 9 pm), `-Name "Storage PC"`.

3. At the end the script shows the **address** (e.g. `http://192.168.1.20:8765`) and the **key** (`PSK-…`). Keep the key safe.

The server now starts with Windows (task *PromoSys Server*, also before anyone signs in) and restarts itself if it ever stops.
The script also opens the port in Windows Firewall for the office network only and stops the PC from going to sleep.

Check it: open `http://localhost:8765` on the server PC — the status page shows the address, free space, the number of
archived orders and the last backup.

## 3. Connect PromoSys (once, on the Admin PC)

PromoSys → **Admin → Company server & backups** → choose **PromoSys Server**, enter the address and the key →
**Test** → **Save for every PC**. Every PromoSys PC uses the server from then on.

- New PDFs, sheet pictures and attachments go to the server (not online).
- **Move online files to the server** copies the files from older versions (stored online) to the server and removes them
  online — this frees the free-plan storage.
- **Archive old orders** keeps only the light details of completed orders older than the chosen months online; the full sheet
  stays on the server and opens from there.
- **Import old order PDFs** adds old NEX ORDER DESK PDFs to the searchable history.
- If you used a shared folder in v0.2, set `DataPath` to that same folder: the server uses the same layout.

## 4. When the server is off or the network is down

PromoSys keeps working. Files that cannot reach the server are kept on that PC (folder `%LocalAppData%\PromoSys\outbox`)
and sent automatically as soon as the server is back; the app shows how many are waiting. Small files (under 1 MB) are put
online instead when the server cannot be reached, so the Order Clerk still sees them — **Move online files to the server**
moves them later.

## 5. Backups and recovery

- Every night (BackupHour) new and changed files are copied to `BackupPath\current`, and the order archive of the day is saved
  as `BackupPath\snapshots\archive-yyyy-MM-dd.zip` (30 days kept). Nothing is ever deleted from the backup copy.
- PromoSys also saves a daily backup of all online order data to `DataPath\backups` (90 days kept).
- Run a backup now: Admin → Company server & backups → **Back up now**.

**Restore after a disk failure** (new disk, same drive letter):

```powershell
powershell -ExecutionPolicy Bypass -File "C:\Program Files\PromoSys Server\restore-server.ps1"
```

**Move to another PC:** install on the new PC with the same `-DataPath`, copy the data folder (or restore from the backup
disk), and copy `%ProgramData%\PromoSysServer\server.json` from the old PC to keep the same key. Then update the address
in PromoSys (Admin → Company server).

## 6. Update and remove

- Update: unzip the new version and run `install-server.ps1` again — the key and settings are kept.
- Remove: `uninstall-server.ps1` (as Administrator). Data and backups are kept.

## 7. Settings file

`%ProgramData%\PromoSysServer\server.json` (readable by Administrators only):

```json
{
  "Port": 8765,
  "DataPath": "D:\\PromoSysData",
  "BackupPath": "E:\\PromoSysBackup",
  "BackupHour": 21,
  "KeepSnapshots": 30,
  "ApiKey": "PSK-XXXX-XXXX-XXXX-XXXX",
  "MaxFileMb": 200,
  "Name": "STORAGE-PC"
}
```

After changing it: restart the task (`Stop-ScheduledTask "PromoSys Server"; Start-ScheduledTask "PromoSys Server"`) or the PC.
A new key (`"ApiKey": ""` → a new one is made at start) must then be entered again in PromoSys.

Logs: `DataPath\logs\server-yyyyMMdd.log`.
