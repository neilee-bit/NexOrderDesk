// PromoSys Demo - user / access-code management (Supabase Edge Function "admin-users")
//
// Access codes: every user signs in with one code only (e.g. "K7QM-4XRT-9PWD"). The code is the password of a
// Supabase Auth user whose e-mail is derived from the code (u<hash>@codes.promosys.app), so the app can sign in
// with the code alone. Codes are shown ONCE (when created or reset); only the last 4 characters are stored.
//
// Actions (POST JSON):
//   { action: "bootstrap", display_name }                 first Admin - only works while no Admin exists
//   { action: "create", display_name, department, ... }  Admin only - returns { user_id, code }
//   { action: "reset_code", user_id }                     Admin only - returns { code }
//   { action: "delete", user_id }                         Admin only
//   { action: "new_recovery_key" }                         an Admin for themselves (after making their password) - { recovery_key }
//   { action: "recover", login_name, recovery_key, password }  anyone - an Admin who forgot the password; returns { recovery_key }
// "create" also works for a Vice-Admin (not for Admin / Vice-Admin accounts).
// The caller is checked here (verify_jwt is off so the first Admin can be created and a forgotten password recovered).
//
// 1.0.3 login names: people sign in with a login name ("kamal-7K2Q", made by the database from the name and a serial code)
// and their secret. Everyone first signs in with the access code and then makes their own password (5 to 8 characters,
// app: LoginRules); from then on the login name and the password. Supabase Auth keeps the password as "PS1:<password>:promosys"
// (its minimum length is 6) and nobody can read it back. A new access code (reset) replaces the password until the person
// makes a new one. An Admin also gets a recovery key (shown once; only its hash is kept in admin_recovery) for
// "Forgot password?"; five wrong recovery keys lock recovery for 30 minutes.
import { createClient } from "npm:@supabase/supabase-js@2";

const URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;
const db = createClient(URL, SERVICE, { auth: { persistSession: false, autoRefreshToken: false } });

const ALPHABET = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"; // no 0/O, 1/I
const cors = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Content-Type": "application/json",
};

function reply(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: cors });
}

/** A random code in groups of 4 (32 letters/digits, each equally likely: 256 is a multiple of 32). */
function newCode(length = 12): string {
  const bytes = new Uint8Array(length);
  crypto.getRandomValues(bytes);
  const chars = Array.from(bytes, (b) => ALPHABET[b % 32]).join("");
  return chars.match(/.{1,4}/g)!.join("-");
}

async function sha256Hex(text: string): Promise<string> {
  const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return Array.from(hash, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** Same rule as the app (LoginRules.PasswordProblem): 5 to 8 characters, a letter and a digit, and a capital letter or a symbol. */
function passwordProblem(pw: string): string | null {
  if (pw.length < 5) return "The password needs at least 5 characters.";
  if (pw.length > 8) return "The password can have at most 8 characters.";
  if (/\s/.test(pw)) return "The password cannot have spaces.";
  if (!/[A-Za-z]/.test(pw) || !/[0-9]/.test(pw)) return "Use letters and at least one digit.";
  if (!/[A-Z]/.test(pw) && !/[^A-Za-z0-9]/.test(pw)) return "Add a capital letter or a symbol (! @ # $ …).";
  if (new Set(pw.toLowerCase()).size < 4) return "Use at least 4 different characters.";
  return null;
}

/** What Supabase Auth keeps for a password (the app does the same: CloudClient.AuthPassword). */
function authPassword(pw: string): string {
  return `PS1:${pw}:promosys`;
}

/** A new recovery key for an Admin (20 characters, about 100 bits); only its hash is stored. */
async function newRecoveryKey(profileId: string): Promise<string> {
  const key = newCode(20);
  const { error } = await db.from("admin_recovery").upsert({
    profile_id: profileId, key_hash: await sha256Hex(profileId + ":" + normalize(key)), fails: 0, locked_until: null,
    created_at: new Date().toISOString(),
  });
  if (error) throw new Error(error.message);
  return key;
}

async function setAdminPassword(userId: string, password: string): Promise<string> {
  const problem = passwordProblem(password);
  if (problem) throw new Error(problem);
  const { error } = await db.auth.admin.updateUserById(userId, { password: authPassword(password) });
  if (error) throw new Error(error.message);
  await db.from("profiles").update({ has_password: true, password_set_at: new Date().toISOString() }).eq("id", userId);
  return await newRecoveryKey(userId);
}

/** Same rule as the app (CloudAuth.Normalize): upper case, letters and digits only. */
function normalize(code: string): string {
  return code.toUpperCase().replace(/[^A-Z0-9]/g, "");
}

async function emailFor(code: string): Promise<string> {
  const data = new TextEncoder().encode(normalize(code));
  const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", data));
  const hex = Array.from(hash, (b) => b.toString(16).padStart(2, "0")).join("");
  return `u${hex.slice(0, 24)}@codes.promosys.app`;
}

type Perms = {
  display_name?: string; department?: string; is_admin?: boolean; can_view_sheets?: boolean;
  can_view_progress?: boolean; sheet_role?: string; can_switch_layout?: boolean; stage_permissions?: string[];
};

function profileFields(p: Perms) {
  return {
    display_name: (p.display_name ?? "").trim().slice(0, 80),
    department: p.department ?? "marketing",
    is_admin: !!p.is_admin,
    can_view_sheets: !!p.can_view_sheets,
    can_view_progress: p.can_view_progress !== false,
    sheet_role: ["none", "clerk", "marketing"].includes(p.sheet_role ?? "") ? p.sheet_role : "none",
    can_switch_layout: !!p.can_switch_layout,
    stage_permissions: Array.isArray(p.stage_permissions) ? p.stage_permissions.map(String) : [],
  };
}

async function createUser(p: Perms) {
  const fields = profileFields(p);
  if (!fields.display_name) throw new Error("Enter the user's name.");
  const code = newCode();
  const { data, error } = await db.auth.admin.createUser({
    email: await emailFor(code), password: normalize(code), email_confirm: true,
    user_metadata: { display_name: fields.display_name },
  });
  if (error || !data.user) throw new Error(error?.message ?? "Could not create the user.");
  const { error: pe } = await db.from("profiles").insert({ id: data.user.id, ...fields, code_hint: code.slice(-4) });
  if (pe) { await db.auth.admin.deleteUser(data.user.id); throw new Error(pe.message); }
  const { data: made } = await db.from("profiles").select("login_name").eq("id", data.user.id).maybeSingle();
  return { user_id: data.user.id, code, login_name: made?.login_name ?? "" };
}

/** The signed-in caller: an Admin, a Vice-Admin (1.0.3: adds users) or nobody who may manage users. */
async function caller(req: Request): Promise<{ id: string; admin: boolean; vice: boolean } | null> {
  const jwt = (req.headers.get("Authorization") ?? "").replace(/^Bearer\s+/i, "");
  if (!jwt) return null;
  const { data, error } = await db.auth.getUser(jwt);
  if (error || !data.user) return null;
  const { data: prof } = await db.from("profiles").select("is_admin, is_vice_admin, active").eq("id", data.user.id).maybeSingle();
  if (!prof?.active || !(prof.is_admin || prof.is_vice_admin)) return null;
  return { id: data.user.id, admin: !!prof.is_admin, vice: !!prof.is_vice_admin };
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: cors });
  if (req.method !== "POST") return reply(405, { error: "POST only" });
  let body: Record<string, unknown>;
  try { body = await req.json(); } catch { return reply(400, { error: "Invalid JSON" }); }
  const action = String(body.action ?? "");

  try {
    if (action === "bootstrap") {
      const { count } = await db.from("profiles").select("id", { count: "exact", head: true }).eq("is_admin", true);
      if ((count ?? 0) > 0) return reply(403, { error: "An Admin already exists." });
      const r = await createUser({
        display_name: String(body.display_name ?? "Admin"), department: "admin", is_admin: true,
        can_view_sheets: true, can_view_progress: true, sheet_role: "clerk", can_switch_layout: true,
      });
      return reply(200, r);
    }

    if (action === "recover") {
      // an Admin who forgot the password: login name + recovery key + a new password (the same answer for every wrong try)
      const wrong = reply(403, { error: "The login name or the recovery key is not right." });
      const name = String(body.login_name ?? "").trim().toLowerCase();
      const key = normalize(String(body.recovery_key ?? ""));
      if (!name || key.length < 16) return wrong;
      const { data: found } = await db.rpc("recovery_profile", { p_name: name });
      const who = Array.isArray(found) ? found[0] : found;
      if (!who || !who.is_admin || !who.active) return wrong;
      const { data: rec } = await db.from("admin_recovery").select("key_hash, fails, locked_until").eq("profile_id", who.id).maybeSingle();
      if (!rec) return wrong;
      if (rec.locked_until && new Date(rec.locked_until) > new Date()) return reply(429, { error: "Too many wrong recovery keys. Try again in 30 minutes." });
      if (await sha256Hex(who.id + ":" + key) !== rec.key_hash) {
        const fails = (rec.fails ?? 0) + 1;
        await db.from("admin_recovery").update({ fails, locked_until: fails >= 5 ? new Date(Date.now() + 30 * 60000).toISOString() : null }).eq("profile_id", who.id);
        return wrong;
      }
      const problem = passwordProblem(String(body.password ?? ""));
      if (problem) return reply(400, { error: problem });
      return reply(200, { recovery_key: await setAdminPassword(who.id, String(body.password)) });
    }

    const who = await caller(req);
    if (!who) return reply(403, { error: "Only an Admin can manage users." });

    if (action === "create") {
      if (!who.admin && (body.is_admin || body.is_vice_admin)) return reply(403, { error: "Only the Admin can add Admin accounts." });
      return reply(200, await createUser(body as Perms));
    }
    if (!who.admin) return reply(403, { error: "Only the Admin can do this." });
    const adminId = who.id;

    if (action === "new_recovery_key") {
      return reply(200, { recovery_key: await newRecoveryKey(adminId) });
    }

    const userId = String(body.user_id ?? "");
    if (!/^[0-9a-f-]{36}$/i.test(userId)) return reply(400, { error: "user_id missing" });

    if (action === "reset_code") {
      const code = newCode();
      const { error } = await db.auth.admin.updateUserById(userId, {
        email: await emailFor(code), password: normalize(code), email_confirm: true,
      });
      if (error) throw new Error(error.message);
      // 1.0.3 a new code replaces the person's password: they sign in with the code and make a new password
      await db.from("profiles").update({ code_hint: code.slice(-4), has_password: false }).eq("id", userId);
      return reply(200, { code });
    }

    if (action === "delete") {
      if (userId === adminId) return reply(400, { error: "You cannot delete your own account." });
      const { error } = await db.auth.admin.deleteUser(userId);
      if (error) throw new Error(error.message);
      return reply(200, { ok: true });
    }

    return reply(400, { error: `Unknown action '${action}'` });
  } catch (e) {
    return reply(400, { error: e instanceof Error ? e.message : String(e) });
  }
});
