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
// The caller is checked here (verify_jwt is off so the first Admin can be created).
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

function newCode(): string {
  const bytes = new Uint8Array(12);
  crypto.getRandomValues(bytes);
  const chars = Array.from(bytes, (b) => ALPHABET[b % 32]).join("");
  return `${chars.slice(0, 4)}-${chars.slice(4, 8)}-${chars.slice(8, 12)}`;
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
  return { user_id: data.user.id, code };
}

async function callerIsAdmin(req: Request): Promise<string | null> {
  const jwt = (req.headers.get("Authorization") ?? "").replace(/^Bearer\s+/i, "");
  if (!jwt) return null;
  const { data, error } = await db.auth.getUser(jwt);
  if (error || !data.user) return null;
  const { data: prof } = await db.from("profiles").select("is_admin, active").eq("id", data.user.id).maybeSingle();
  return prof?.is_admin && prof?.active ? data.user.id : null;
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

    const adminId = await callerIsAdmin(req);
    if (!adminId) return reply(403, { error: "Only an Admin can manage users." });

    if (action === "create") return reply(200, await createUser(body as Perms));

    const userId = String(body.user_id ?? "");
    if (!/^[0-9a-f-]{36}$/i.test(userId)) return reply(400, { error: "user_id missing" });

    if (action === "reset_code") {
      const code = newCode();
      const { error } = await db.auth.admin.updateUserById(userId, {
        email: await emailFor(code), password: normalize(code), email_confirm: true,
      });
      if (error) throw new Error(error.message);
      await db.from("profiles").update({ code_hint: code.slice(-4) }).eq("id", userId);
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
