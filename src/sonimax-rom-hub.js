// SoniMax Cloud ROM Hub — Cloudflare Worker + KV (Binding: ROM_KV)
// Deploy tại: Build -> Compute -> Workers & Pages -> sonimax-rom-hub -> Edit Code

const DEFAULT_API_KEY = "SMX-ROM-HUB-2026-KAI";

function json(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      "Access-Control-Allow-Origin": "*",
      "Access-Control-Allow-Headers": "*",
      "Access-Control-Allow-Methods": "GET, POST, DELETE, OPTIONS",
    },
  });
}

function safeDecode(val) {
  if (!val) return "";
  try { return decodeURIComponent(val).trim(); } catch { return String(val).trim(); }
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS") return json({ ok: true });

    const url = new URL(request.url);
    const path = url.pathname;

    if (path === "/" || path === "/health") {
      return json({ ok: true, service: "sonimax-rom-hub", hasKv: !!env.ROM_KV });
    }

    if (!env.ROM_KV) {
      return json({ ok: false, error: "Chưa gắn KV Binding tên ROM_KV trong Settings -> Bindings!" }, 500);
    }

    const expectedKey = env.API_KEY || DEFAULT_API_KEY;
    const reqKey = request.headers.get("X-SoniMax-Key") || url.searchParams.get("key") || "";
    if (reqKey !== expectedKey) {
      return json({ ok: false, error: "Unauthorized" }, 401);
    }

    // 1. Danh sách toàn bộ ROM trong kho
    if (path === "/list" && request.method === "GET") {
      const items = [];
      let cursor = undefined;
      while (true) {
        const page = await env.ROM_KV.list({ prefix: "rom:", cursor, limit: 1000 });
        for (const k of page.keys) {
          if (k.metadata) items.push(k.metadata);
        }
        if (page.list_complete) break;
        cursor = page.cursor;
      }
      items.sort((a, b) => (b.uploadedAt || "").localeCompare(a.uploadedAt || ""));
      return json({ ok: true, count: items.length, items });
    }

    // 2. Kiểm tra ROM đã có trong kho chưa (chống trùng theo SHA-256)
    if (path === "/exists" && request.method === "GET") {
      const sha = (url.searchParams.get("sha") || "").toLowerCase().trim();
      if (!/^[a-f0-9]{64}$/.test(sha)) return json({ ok: false, error: "Invalid sha256" }, 400);
      const res = await env.ROM_KV.getWithMetadata("rom:" + sha, "arrayBuffer");
      return json({ ok: true, exists: res.value !== null, item: res.metadata || null });
    }

    // 3. Tải file ROM (nén GZip) về máy
    if (path === "/download" && request.method === "GET") {
      const sha = (url.searchParams.get("sha") || "").toLowerCase().trim();
      if (!/^[a-f0-9]{64}$/.test(sha)) return json({ ok: false, error: "Invalid sha256" }, 400);
      const res = await env.ROM_KV.getWithMetadata("rom:" + sha, "arrayBuffer");
      if (!res.value) return json({ ok: false, error: "Không tìm thấy ROM trong kho" }, 404);
      const fname = (res.metadata && res.metadata.model ? res.metadata.model.replace(/[^a-zA-Z0-9._-]/g, "_") : sha.slice(0, 12)) + ".bin.gz";
      return new Response(res.value, {
        status: 200,
        headers: {
          "Content-Type": "application/gzip",
          "Content-Disposition": `attachment; filename="${fname}"`,
          "X-Rom-Sha256": sha,
          "Access-Control-Allow-Origin": "*",
        },
      });
    }

    // 4. Đẩy ROM mới lên kho (body = GZip của ROM 1MB đã xóa MAC)
    if (path === "/upload" && request.method === "POST") {
      const sha = (request.headers.get("X-Rom-Sha256") || "").toLowerCase().trim();
      if (!/^[a-f0-9]{64}$/.test(sha)) return json({ ok: false, error: "Thiếu hoặc sai mã SHA-256" }, 400);

      const existing = await env.ROM_KV.getWithMetadata("rom:" + sha, "arrayBuffer");
      if (existing.value !== null) {
        return json({ ok: true, duplicate: true, item: existing.metadata || { sha256: sha } });
      }

      const buf = await request.arrayBuffer();
      if (buf.byteLength < 1024 || buf.byteLength > 2 * 1024 * 1024) {
        return json({ ok: false, error: "Kích thước file nén không hợp lệ (" + buf.byteLength + " bytes)" }, 400);
      }

      const metadata = {
        sha256: sha,
        model: safeDecode(request.headers.get("X-Rom-Model")) || ("ROM_" + sha.slice(0, 8)),
        chip: safeDecode(request.headers.get("X-Rom-Chip")) || "BLUECRWN",
        flashId: safeDecode(request.headers.get("X-Rom-FlashId")) || "",
        groups: parseInt(request.headers.get("X-Rom-Groups") || "0", 10) || 0,
        btName: safeDecode(request.headers.get("X-Rom-BtName")) || "",
        rawSize: parseInt(request.headers.get("X-Rom-RawSize") || "1048576", 10) || 1048576,
        gzSize: buf.byteLength,
        uploader: safeDecode(request.headers.get("X-Rom-Uploader")) || "SoniMax",
        uploadedAt: new Date().toISOString().replace("T", " ").slice(0, 19),
      };

      await env.ROM_KV.put("rom:" + sha, buf, { metadata });
      return json({ ok: true, duplicate: false, item: metadata });
    }

    // 5. Đổi tên Model ROM (dành cho Admin)
    if (path === "/rename" && request.method === "POST") {
      const sha = (url.searchParams.get("sha") || request.headers.get("X-Rom-Sha256") || "").toLowerCase().trim();
      const newModel = safeDecode(url.searchParams.get("model") || request.headers.get("X-Rom-Model") || "");
      if (!/^[a-f0-9]{64}$/.test(sha)) return json({ ok: false, error: "Invalid sha256" }, 400);
      if (!newModel || newModel.length < 2) return json({ ok: false, error: "Tên Model mới không hợp lệ" }, 400);
      const res = await env.ROM_KV.getWithMetadata("rom:" + sha, "arrayBuffer");
      if (!res.value) return json({ ok: false, error: "Không tìm thấy ROM trong kho" }, 404);
      const meta = Object.assign({}, res.metadata || { sha256: sha }, { model: newModel });
      await env.ROM_KV.put("rom:" + sha, res.value, { metadata: meta });
      return json({ ok: true, item: meta });
    }

    // 6. Xóa ROM khỏi kho (nếu cần dọn)
    if (path === "/delete" && request.method === "DELETE") {
      const sha = (url.searchParams.get("sha") || "").toLowerCase().trim();
      if (!/^[a-f0-9]{64}$/.test(sha)) return json({ ok: false, error: "Invalid sha256" }, 400);
      await env.ROM_KV.delete("rom:" + sha);
      return json({ ok: true, deleted: sha });
    }

    return json({ ok: false, error: "Not found" }, 404);
  },
};
