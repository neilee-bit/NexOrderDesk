// PromoSys - quotation assistant (Supabase Edge Function "quote-agent")
//
// The app sends the conversation and the current quotation; this function adds the company knowledge (prices, products,
// terms - Admin → Quotations → AI agent) and calls the Admin's OpenAI-compatible provider (e.g. https://api.experientiallabs.ai/v1).
// The API key is kept in the agent_secrets table and never reaches the PCs.
//
// POST JSON (signed-in staff only):
//   { action: "chat", messages: [{role, content}], quotation: {...} }  -> { reply, quotation | null, model }
//   { action: "models" }                                               -> { models: [ids] }   (Admin)
//   { action: "test" }                                                 -> { ok, model, reply } (Admin)
import { createClient } from "npm:@supabase/supabase-js@2";

const URL = Deno.env.get("SUPABASE_URL")!;
const SERVICE = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;
const db = createClient(URL, SERVICE, { auth: { persistSession: false, autoRefreshToken: false } });
const cors = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Content-Type": "application/json",
};
const reply = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: cors });

type Cfg = { base_url?: string; model?: string; knowledge?: string; enabled?: boolean; temperature?: number };

const RULES = `You are the quotation assistant of a custom garment and printing company in Sri Lanka (currency LKR, "Rs").
You help staff build a customer quotation step by step and keep changing it when they ask.
Use ONLY the company knowledge below for products, prices and terms. If a price is not in the knowledge, ask for it - never invent prices.
Always answer with ONE JSON object and nothing else:
{"reply": "<short answer for the staff member, in the language they used>",
 "quotation": {"title": "...", "customer": "...", "customer_phone": "...", "customer_address": "...",
               "items": [{"description": "...", "qty": 0, "unit_price": 0}], "discount": 0, "notes": "...",
               "letterhead": "pro" | "iro", "valid_days": 14}}
Give the COMPLETE quotation every time (all items, not only the changed ones). Leave "quotation" null when nothing changes.
Item descriptions: clear and short, e.g. "Round neck T-shirt, 180 GSM cotton, 2-colour screen print front". Quantities and prices are numbers.
"notes" holds terms (delivery time, advance %, validity) from the company knowledge.`;

function extractJson(text: string): any | null {
  const fenced = text.match(/```(?:json)?\s*([\s\S]*?)```/i);
  const candidates = [fenced?.[1], text];
  for (const c of candidates) {
    if (!c) continue;
    const start = c.indexOf("{"), end = c.lastIndexOf("}");
    if (start < 0 || end <= start) continue;
    try { return JSON.parse(c.slice(start, end + 1)); } catch { /* next */ }
  }
  return null;
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: cors });
  try {
    const jwt = (req.headers.get("authorization") ?? "").replace(/^Bearer\s+/i, "");
    const { data: u } = await db.auth.getUser(jwt);
    if (!u?.user) return reply(401, { error: "Sign in again." });
    const { data: me } = await db.from("profiles").select("display_name,is_admin,can_view_sheets,can_finance_check,active").eq("id", u.user.id).single();
    if (!me?.active || !(me.is_admin || me.can_view_sheets || me.can_finance_check)) return reply(403, { error: "Not allowed." });

    const body = await req.json().catch(() => ({}));
    const action = String(body.action ?? "chat");
    const { data: s } = await db.from("app_settings").select("value").eq("key", "quote_agent").maybeSingle();
    const cfg: Cfg = (s?.value ?? {}) as Cfg;
    const { data: k } = await db.from("agent_secrets").select("value").eq("key", "quote_agent").maybeSingle();
    const key = k?.value ?? "";
    const base = (cfg.base_url || "https://api.experientiallabs.ai/v1").replace(/\/+$/, "");
    if (!key) return reply(400, { error: "The AI agent is not set up yet: the Admin adds the API key in Admin → Quotations." });
    if (cfg.enabled === false && action === "chat") return reply(400, { error: "The AI agent is switched off (Admin → Quotations)." });

    if (action === "models") {
      if (!me.is_admin) return reply(403, { error: "Admin only." });
      const r = await fetch(`${base}/models`, { headers: { Authorization: `Bearer ${key}` } });
      const j = await r.json().catch(() => ({}));
      if (!r.ok) return reply(502, { error: `The provider answered ${r.status}: ${JSON.stringify(j).slice(0, 300)}` });
      const models = (j.data ?? j.models ?? []).map((m: any) => m.id ?? m.name ?? String(m)).filter(Boolean);
      return reply(200, { models });
    }

    const model = cfg.model || "gpt-6-luna";
    let messages: { role: string; content: string }[];
    if (action === "test") {
      if (!me.is_admin) return reply(403, { error: "Admin only." });
      messages = [{ role: "system", content: RULES }, { role: "user", content: "Say hello in one short sentence. quotation: null" }];
    } else {
      const history = Array.isArray(body.messages) ? body.messages.slice(-20) : [];
      const quote = JSON.stringify(body.quotation ?? {}).slice(0, 12000);
      messages = [
        { role: "system", content: `${RULES}\n\n=== COMPANY KNOWLEDGE (prices, products, terms) ===\n${(cfg.knowledge ?? "").slice(0, 30000)}\n=== END ===` },
        { role: "system", content: `Current quotation (JSON): ${quote}\nStaff member: ${me.display_name}. Today: ${new Date().toISOString().slice(0, 10)}.` },
        ...history.filter((m: any) => m && (m.role === "user" || m.role === "assistant") && typeof m.content === "string")
                  .map((m: any) => ({ role: m.role, content: String(m.content).slice(0, 4000) })),
      ];
    }

    const r = await fetch(`${base}/chat/completions`, {
      method: "POST",
      headers: { Authorization: `Bearer ${key}`, "Content-Type": "application/json" },
      body: JSON.stringify({ model, messages, temperature: cfg.temperature ?? 0.2, max_tokens: 1800 }),
    });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) return reply(502, { error: `The AI provider answered ${r.status}: ${(j.error?.message ?? JSON.stringify(j)).slice(0, 300)}` });
    const text: string = j.choices?.[0]?.message?.content ?? "";
    const parsed = extractJson(text);
    if (action === "test") return reply(200, { ok: true, model, reply: parsed?.reply ?? text.slice(0, 300) });
    if (!parsed) return reply(200, { reply: text.trim() || "(no answer)", quotation: null, model });
    return reply(200, { reply: String(parsed.reply ?? ""), quotation: parsed.quotation ?? null, model });
  } catch (e) {
    return reply(500, { error: String((e as Error)?.message ?? e) });
  }
});
