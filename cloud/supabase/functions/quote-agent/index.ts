// PromoSys - quotation assistant (Supabase Edge Function "quote-agent")  v0.6.10
//
// The app sends the conversation, the current quotation and (when known) the customer; this function adds the company
// knowledge (Admin → Quotations → AI agent), the assistant memory (prices / facts the team taught it) and calls the
// chosen provider: OpenRouter, Groq or any OpenAI-compatible URL. Every API key is kept in the agent_secrets table
// (key "quote_agent:<provider>") and never reaches the PCs.
//
// POST JSON (signed-in staff only):
//   { action: "chat", messages: [{role, content}], quotation: {...}, customer?: {...}, model?: "provider|model" }
//        -> { reply, quotation | null, remembered: [..], model }
//   { action: "models", provider }   -> { models: [{ id, name, free }] }   (Admin)
//   { action: "test", model? }        -> { ok, model, reply }               (Admin)
//   { action: "quote", slot, day }    -> { text }                             (everyone signed in, v0.6.1)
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

type Cfg = { base_url?: string; model?: string; knowledge?: string; enabled?: boolean; temperature?: number; provider?: string; models?: string[] };

const PROVIDERS: Record<string, string> = {
  openrouter: "https://openrouter.ai/api/v1",
  groq: "https://api.groq.com/openai/v1",
};

const RULES = `You are the quotation assistant of Promotees, a custom garment and sublimation printing company in Sri Lanka (currency LKR, "Rs").
You help staff build a customer quotation step by step and keep changing it when they ask.

LANGUAGE: staff write in English, Sinhala (සිංහල) or Singlish (Sinhala in English letters). Understand all three.
Answer "reply" in the same language style the staff member used (short). The QUOTATION itself is always in clear, formal English.
Singlish / Sinhala words:
  koteshan / kotation / කොටේෂන් = quotation | denna / දෙන්න = give, make | hadanna / හදන්න = make
  10kata / 10ta / 10ට / 10කට = for 10 pieces (quantity 10) | qty 5yi = quantity is 5 | ekak / එකක් = one (each) | "ekak 800yi" = 800 each
  unit price eka 1300yi / ඒකක මිල 1300යි = the unit price is 1300 | yi / යි = is | ganana / gana / mila / ගණන / මිල = price | rupiyal / රුපියල් = rupees
  thawa / තව = also, one more | add karanna / එකතු කරන්න = add | ain karanna / අයින් කරන්න = remove | wenas karanna / වෙනස් කරන්න = change
  adu karanna / අඩු කරන්න = reduce | wadi karanna / වැඩි කරන්න = increase | yanawa / යනවා = goes on it, is included | ona / ඕන = needed
  deka(k) / දෙක = 2, thuna / තුන = 3, hathara / හතර = 4, paha / පහ = 5, haya = 6, hatha = 7, ata = 8, namaya = 9, dahaya / දහය = 10, siyaya / සියය = 100
  kalu / කළු = black, sudu / සුදු = white, rathu / රතු = red, nil / නිල් = blue, kola / කොළ = green, kaha / කහ = yellow, alu / අළු = grey, dam = purple
  materal / material / රෙද්ද = material (fabric) | wetlook = Wet look | piping = piping | kalisam / කලිසම = trousers (bottom) | athkota / අත්කොට = short sleeve | athdiga / අත්දිග = long sleeve
  mathaka thiyaganna / මතක තියාගන්න / remember = save this for later (see "remember")

QUOTATION STYLE (the company letter):
- title: "Quotation for Supply of <products>", e.g. "Quotation for Supply of T-shirts & Bottoms".
- Each item: "description" is the item title, e.g. "Short Sleeve T-shirt with following specifications";
  "specs" are short bullet lines, e.g. ["Material – Wet look 160GSM 1st quality material", "With Full Sublimation"].
- One price: "unit_price". Different prices per size range: put the ranges in "prices": [{"label": "KS to 2XS", "price": 1000}, ...] and unit_price 0.
- Quantities and prices are plain numbers (no commas, no "Rs").
- PRICES: use prices the staff gives in the chat, the company knowledge and the assistant memory. Never invent a price - if one is missing, ask for it.
- "notes" are the Terms & Conditions, one per line (keep the existing ones unless asked to change them).

MEMORY: when the staff teaches you something to keep for future quotations (a price, a product detail, a customer fact) or says
"remember" / "mathaka thiyaganna", add a short, self-contained line to "remember", e.g. "Wet look 160GSM full sublimation T-shirt: Rs 1150 each (100+ pcs)".
Only things that stay true; nothing about one quotation only.

CUSTOMER: when registered customer details are given (phone / address), use them to fill the customer name, phone and address.

NEW QUOTATION EVERY TIME (v0.6.10): build ONLY from the "Current quotation" JSON and what the staff writes in THIS chat.
- If the current quotation has no items, it is a new, empty quotation: start it fresh. Do not add items, quantities, specs,
  titles or prices from earlier quotations, earlier chats, the format example or the memory unless the staff asks for them here.
- The memory and the company knowledge are only for looking up prices / product facts the staff mentions.
- Keep the quotation format: title, salutation, intro, items with specs, prices, terms (notes) exactly as the current quotation has them.

ALWAYS answer with ONE JSON object and nothing else:
{"reply": "<short answer>",
 "quotation": {"title": "...", "customer": "...", "customer_phone": "...", "customer_address": "...",
               "salutation": "Dear Sir,", "intro": "...",
               "items": [{"description": "...", "specs": ["..."], "qty": 0, "unit_price": 0, "prices": [{"label": "...", "price": 0}]}],
               "discount": 0, "notes": "...", "letterhead": "pro" | "iro", "valid_days": 30, "show_total": false},
 "remember": []}
Give the COMPLETE quotation every time (all items, not only the changed ones). Use "quotation": null when nothing changes.`;

// a worked example (Singlish in, letter-style quotation out)
const EXAMPLE_USER = "koteshan ekak denna t shirt 10kata unit price eka 1300yi wetlook material 160 gsm full sublimation, thawa bottom ekak add karanna tricot black color materal piping dekak yanawa qty 5yi ekak 800yi";
const EXAMPLE_ANSWER = JSON.stringify({
  reply: "Hari, T-shirt 10 (Rs 1300) saha bottom 5 (Rs 800) ekka quotation eka haduwa.",
  quotation: {
    title: "Quotation for Supply of T-shirts & Bottoms",
    items: [
      { description: "T-shirt with following specifications", specs: ["Material – Wet look 160GSM", "With Full Sublimation"], qty: 10, unit_price: 1300, prices: [] },
      { description: "Bottom with following specifications", specs: ["Material – Tricot Black", "With 2 piping"], qty: 5, unit_price: 800, prices: [] },
    ],
  },
  remember: [],
});

function extractJson(text: string): any | null {
  const fenced = text.match(/```(?:json)?\s*([\s\S]*?)```/i);
  for (const c of [fenced?.[1], text]) {
    if (!c) continue;
    const start = c.indexOf("{"), end = c.lastIndexOf("}");
    if (start < 0 || end <= start) continue;
    try { return JSON.parse(c.slice(start, end + 1)); } catch { /* next */ }
  }
  return null;
}

/** "groq|llama-3.3-70b-versatile" → provider + model; a plain id belongs to the main provider. */
function splitModel(spec: string, cfg: Cfg): { provider: string; model: string } {
  const i = spec.indexOf("|");
  if (i > 0) return { provider: spec.slice(0, i).toLowerCase(), model: spec.slice(i + 1) };
  return { provider: (cfg.provider || "custom").toLowerCase(), model: spec };
}

function baseOf(provider: string, cfg: Cfg) {
  return (PROVIDERS[provider] || cfg.base_url || "https://api.experientiallabs.ai/v1").replace(/\/+$/, "");
}

async function keyOf(provider: string): Promise<string> {
  const { data } = await db.from("agent_secrets").select("key,value").in("key", [`quote_agent:${provider}`, "quote_agent"]);
  const own = data?.find((r: any) => r.key === `quote_agent:${provider}`)?.value ?? "";
  if (own) return own;
  // the v0.5 key belongs to the "other / custom" provider
  return provider === "custom" ? (data?.find((r: any) => r.key === "quote_agent")?.value ?? "") : "";
}

function headers(provider: string, key: string) {
  const h: Record<string, string> = { Authorization: `Bearer ${key}`, "Content-Type": "application/json" };
  if (provider === "openrouter") { h["HTTP-Referer"] = "https://promotees.lk"; h["X-Title"] = "PromoSys"; }
  return h;
}

async function complete(provider: string, key: string, base: string, model: string, messages: any[], temperature: number) {
  const send = (json: boolean) => fetch(`${base}/chat/completions`, {
    method: "POST",
    headers: headers(provider, key),
    body: JSON.stringify({ model, messages, temperature, max_tokens: 2200, ...(json ? { response_format: { type: "json_object" } } : {}) }),
  });
  let r = await send(true);
  let j: any = await r.json().catch(() => ({}));
  // some models do not support JSON mode: ask again without it
  if (!r.ok && (r.status === 400 || r.status === 422)) { r = await send(false); j = await r.json().catch(() => ({})); }
  if (!r.ok) throw new Error(`The AI provider answered ${r.status}: ${(j.error?.message ?? JSON.stringify(j)).slice(0, 300)}`);
  return String(j.choices?.[0]?.message?.content ?? "");
}

Deno.serve(async (req) => {
  if (req.method === "OPTIONS") return new Response("ok", { headers: cors });
  try {
    const jwt = (req.headers.get("authorization") ?? "").replace(/^Bearer\s+/i, "");
    const { data: u } = await db.auth.getUser(jwt);
    if (!u?.user) return reply(401, { error: "Sign in again." });
    const { data: me } = await db.from("profiles").select("id,display_name,is_admin,can_view_sheets,can_finance_check,department,active").eq("id", u.user.id).single();
    if (!me?.active) return reply(403, { error: "Not allowed." });
    const body = await req.json().catch(() => ({}));
    const action = String(body.action ?? "chat");
    // v0.6.1: everyone signed in gets the Home line; the quotation tools are for Marketing, the Order Clerk, Finance, Owners and the Admin
    if (action !== "quote" && !(me.is_admin || me.can_view_sheets || me.can_finance_check || me.department === "owner")) return reply(403, { error: "Not allowed." });
    const { data: s } = await db.from("app_settings").select("value").eq("key", "quote_agent").maybeSingle();
    const cfg: Cfg = (s?.value ?? {}) as Cfg;

    // ---- v0.6.1: a short line for the Home page (morning / afternoon / evening / night), new each time
    if (action === "quote") {
      const qspec = cfg.model || (cfg.models ?? [])[0] || "";
      if (!qspec || cfg.enabled === false) return reply(200, { text: "" });
      const q = splitModel(qspec, cfg);
      const qkey = await keyOf(q.provider);
      if (!qkey) return reply(200, { text: "" });
      const slot = ["morning", "afternoon", "evening", "night"].includes(String(body.slot)) ? String(body.slot) : "day";
      const topics = ["teamwork", "quality", "care for the customer", "finishing on time", "small details", "creativity", "calm focus", "pride in good work", "learning", "kindness"];
      const topic = topics[Math.floor(Math.random() * topics.length)];
      const prompt = `Write ONE short, original, uplifting line (max 18 words) for the ${slot} for staff of a custom garment printing company in Sri Lanka. ` +
                     `Theme: ${topic}. Today is ${String(body.day ?? "")}. No quotation marks, no emojis, no hashtags, no names. ` +
                     `Answer as JSON: {"text": "..."}`;
      try {
        const text = await complete(q.provider, qkey, baseOf(q.provider, cfg), q.model,
          [{ role: "system", content: "You write short original motivational lines. Answer only with JSON." }, { role: "user", content: prompt }], 1.0);
        const line = String(extractJson(text)?.text ?? text).replace(/^["'\s]+|["'\s]+$/g, "").slice(0, 160);
        return reply(200, { text: line, author: "" });
      } catch { return reply(200, { text: "" }); }
    }

    // ---- the models of a provider (Admin): free ones marked
    if (action === "models") {
      if (!me.is_admin) return reply(403, { error: "Admin only." });
      const provider = String(body.provider ?? cfg.provider ?? "custom").toLowerCase();
      const key = await keyOf(provider);
      if (!key) return reply(400, { error: "Save the API key of this provider first." });
      const r = await fetch(`${baseOf(provider, cfg)}/models`, { headers: headers(provider, key) });
      const j: any = await r.json().catch(() => ({}));
      if (!r.ok) return reply(502, { error: `The provider answered ${r.status}: ${JSON.stringify(j).slice(0, 300)}` });
      const list = (j.data ?? j.models ?? []).map((m: any) => {
        const id = String(m.id ?? m.name ?? m);
        const p = m.pricing ?? {};
        const free = provider === "groq" || id.endsWith(":free") || (p.prompt !== undefined && Number(p.prompt) === 0 && Number(p.completion ?? 0) === 0);
        return { id, name: String(m.name ?? id), free, context: m.context_length ?? m.context_window ?? null };
      }).filter((m: any) => m.id && !/whisper|tts|guard|embed|playai/i.test(m.id));
      list.sort((a: any, b: any) => Number(b.free) - Number(a.free) || a.id.localeCompare(b.id));
      return reply(200, { models: list });
    }

    // ---- which model: the one picked in the app (if the Admin made it available), else the default
    const allowed = new Set([...(cfg.models ?? []), cfg.model ?? ""].filter(Boolean));
    let spec = String(body.model ?? "");
    if (!spec || (!allowed.has(spec) && !(me.is_admin && action === "test"))) spec = cfg.model || (cfg.models ?? [])[0] || "gpt-6-luna";
    const { provider, model } = splitModel(spec, cfg);
    const key = await keyOf(provider);
    if (!key) return reply(400, { error: "The AI agent is not set up yet: the Admin adds the API key in Admin → Quotations." });
    if (cfg.enabled === false && action === "chat") return reply(400, { error: "The AI agent is switched off (Admin → Quotations)." });
    const base = baseOf(provider, cfg);

    if (action === "test") {
      if (!me.is_admin) return reply(403, { error: "Admin only." });
      const text = await complete(provider, key, base, model,
        [{ role: "system", content: RULES }, { role: "user", content: "Say hello in one short sentence. quotation: null" }], 0.2);
      return reply(200, { ok: true, model: spec, reply: extractJson(text)?.reply ?? text.slice(0, 300) });
    }

    // ---- chat
    const { data: mem } = await db.from("agent_memory").select("kind,text").order("created_at", { ascending: false }).limit(400);
    const memory = (mem ?? []).map((m: any) => `- [${m.kind}] ${m.text}`).join("\n").slice(0, 20000);
    const history = Array.isArray(body.messages) ? body.messages.slice(-20) : [];
    const quote = JSON.stringify(body.quotation ?? {}).slice(0, 12000);
    const customer = body.customer ? JSON.stringify(body.customer).slice(0, 4000) : "";
    const messages = [
      { role: "system", content: `${RULES}\n\n=== COMPANY KNOWLEDGE (prices, products, terms) ===\n${(cfg.knowledge ?? "").slice(0, 30000)}\n=== END ===` },
      { role: "system", content: `=== ASSISTANT MEMORY (taught by the team; newest first) ===\n${memory || "(empty)"}\n=== END ===` },
      // v0.6.10 the worked example is a format reference only (no longer a chat turn the model could carry on)
      { role: "system", content: `FORMAT EXAMPLE ONLY - not this customer, never reuse its items or prices.\nStaff wrote: ${EXAMPLE_USER}\nYou answered: ${EXAMPLE_ANSWER}\n=== END OF EXAMPLE ===` },
      { role: "system", content: `Current quotation (JSON): ${quote}\n${customer ? `Customer details (from PromoSys): ${customer}\n` : ""}Staff member: ${me.display_name}. Today: ${new Date().toISOString().slice(0, 10)}.` },
      ...history.filter((m: any) => m && (m.role === "user" || m.role === "assistant") && typeof m.content === "string")
                .map((m: any) => ({ role: m.role, content: String(m.content).slice(0, 4000) })),
    ];
    const text = await complete(provider, key, base, model, messages, cfg.temperature ?? 0.2);
    const parsed = extractJson(text);
    if (!parsed) return reply(200, { reply: text.trim() || "(no answer)", quotation: null, remembered: [], model: spec });

    // keep what it was taught (short lines, no duplicates, the memory holds 400)
    const remembered: string[] = [];
    const known = new Set((mem ?? []).map((m: any) => String(m.text).trim().toLowerCase()));
    for (const r of (Array.isArray(parsed.remember) ? parsed.remember : []).slice(0, 5)) {
      const t = String(r ?? "").trim().slice(0, 600);
      if (t.length < 4 || known.has(t.toLowerCase()) || (mem?.length ?? 0) + remembered.length >= 400) continue;
      const kind = /rs\.?\s*\d|\d+\s*(each|per|\/-)|price|mila|ganana/i.test(t) ? "price" : "fact";
      const { error } = await db.from("agent_memory").insert({ kind, text: t, created_by: me.id, created_by_name: `${me.display_name} (assistant)` });
      if (!error) { remembered.push(t); known.add(t.toLowerCase()); }
    }
    return reply(200, { reply: String(parsed.reply ?? ""), quotation: parsed.quotation ?? null, remembered, model: spec });
  } catch (e) {
    return reply(500, { error: String((e as Error)?.message ?? e) });
  }
});
