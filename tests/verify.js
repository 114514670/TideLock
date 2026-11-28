// 交叉验证：原版潮汐V3 JS（粘贴自 潮汐核心.txt，未改动算法逻辑）
// 输入: tests/vector.json (password, saltHex, iv1Hex, iv2Hex, plainB64)
// 输出: verify_out.json (keysHex..., driftOutHex, sealB64)
'use strict';
const fs = require('fs');
const { webcrypto: subtle } = require('crypto');
const crypto = globalThis.crypto || subtle;
const te = new TextEncoder(), td = new TextDecoder();

/* ================= 原版核心（逐字对齐 潮汐核心.txt） ================= */
function concatBytes(parts) {
    let n = 0;
    for (const p of parts) n += p.length;
    const out = new Uint8Array(n);
    let o = 0;
    for (const p of parts) { out.set(p, o); o += p.length; }
    return out;
}
function rol32(x, n) { x >>>= 0; return ((x << n) | (x >>> (32 - n))) >>> 0; }
function makeRng(keyBytes, domain) {
    const s = [0x243F6A88, 0x85A308D3, 0x13198A2E, 0x03707344];
    let acc = Math.imul(domain, 0x9E3779B9) >>> 0;
    for (let i = 0; i < keyBytes.length; i++) {
        acc = (acc + keyBytes[i] + 0x5A5A) >>> 0;
        const j = i & 3;
        s[j] = (Math.imul(s[j] ^ acc, 0x85EBCA6B) ^ (s[j] >>> 13)) >>> 0;
        if ((i & 7) === 7) s[(i + 1) & 3] = (s[(i + 1) & 3] + s[j]) >>> 0;
    }
    const rng = {
        s, next() {
            const st = this.s;
            const r = Math.imul(rol32(Math.imul(st[1], 5) >>> 0, 7), 9) >>> 0;
            const t = (st[1] << 9) >>> 0;
            st[2] = (st[2] ^ st[0]) >>> 0;
            st[3] = (st[3] ^ st[1]) >>> 0;
            st[1] = (st[1] ^ st[2]) >>> 0;
            st[0] = (st[0] ^ st[3]) >>> 0;
            st[2] = (st[2] ^ t) >>> 0;
            st[3] = rol32(st[3], 11);
            return r;
        }
    };
    for (let i = 0; i < 16; i++) rng.next();
    return rng;
}
function tideChain(bytes, key, domain, forward, inverse) {
    const n = bytes.length, out = bytes.slice();
    if (!n) return out;
    const rng = makeRng(key, domain);
    let tide = rng.next(), flow = rng.next();
    for (let k = 0; k < n; k++) {
        if (k > 0 && (k & 3) === 0) flow = rng.next();
        const idx = forward ? k : (n - 1 - k);
        let x = (tide ^ Math.imul(idx + 0x1F, 0x9E3779B1) ^ 0x632BE59B) >>> 0;
        x = Math.imul(x ^ (x >>> 15), 0x2C1B3C6D) >>> 0;
        x = Math.imul(x ^ (x >>> 12), 0x297A2D39) >>> 0;
        x = (x ^ (x >>> 15)) >>> 0;
        const cur = out[idx];
        const nxt = (cur ^ (x & 0xFF) ^ (flow & 0xFF) ^ (tide & 0xFF)) & 0xFF;
        out[idx] = nxt;
        const feed = inverse ? cur : nxt;
        tide = rol32((tide + Math.imul(feed, 31) + idx) >>> 0, 7);
    }
    return out;
}
function tidePermute(bytes, key, domain, inverse) {
    const n = bytes.length, out = bytes.slice();
    if (n < 2) return out;
    const rng = makeRng(key, domain);
    const swaps = new Uint32Array(n - 1);
    for (let i = n - 1, si = 0; i > 0; i--, si++) swaps[si] = rng.next() % (i + 1);
    if (!inverse) {
        let si = 0;
        for (let i = n - 1; i > 0; i--) { const j = swaps[si++]; const t = out[i]; out[i] = out[j]; out[j] = t; }
    } else {
        for (let i = 1; i < n; i++) { const j = swaps[swaps.length - i]; const t = out[i]; out[i] = out[j]; out[j] = t; }
    }
    return out;
}
function drift(b, key) { b = tideChain(b, key, 0x51, true, false); b = tidePermute(b, key, 0x51, false); b = tideChain(b, key, 0xA7, false, false); return b; }
function undrift(b, key) { b = tideChain(b, key, 0xA7, false, true); b = tidePermute(b, key, 0x51, true); b = tideChain(b, key, 0x51, true, true); return b; }

async function subKeys(password, salt) {
    const base = await crypto.subtle.importKey('raw', te.encode(password), 'PBKDF2', false, ['deriveBits']);
    const master = new Uint8Array(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt, iterations: 600000 }, base, 256));
    async function sub(tag) {
        const k = await crypto.subtle.importKey('raw', master, { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
        return new Uint8Array(await crypto.subtle.sign('HMAC', k, te.encode('TIDE3/' + tag)));
    }
    return { aes1: await sub('AES-GATE-1'), aes2: await sub('AES-GATE-2'), drift1: await sub('TIDE-DRIFT-1'), drift2: await sub('TIDE-DRIFT-2') };
}
async function aesGcm(keyBytes, iv, data, aad, encrypting) {
    const key = await crypto.subtle.importKey('raw', keyBytes, 'AES-GCM', false, [encrypting ? 'encrypt' : 'decrypt']);
    const algo = { name: 'AES-GCM', iv, additionalData: aad, tagLength: 128 };
    return new Uint8Array(encrypting ? await crypto.subtle.encrypt(algo, key, data) : await crypto.subtle.decrypt(algo, key, data));
}
/* ================= 原版核心结束 ================= */

const hex = (u8) => Buffer.from(u8).toString('hex');
const unhex = (s) => new Uint8Array(Buffer.from(s, 'hex'));
const b64 = (u8) => Buffer.from(u8).toString('base64');
const unb64 = (s) => new Uint8Array(Buffer.from(s, 'base64'));

(async () => {
    const v = JSON.parse(fs.readFileSync(process.argv[2] || 'vector.json', 'utf8'));
    const salt = unhex(v.saltHex);
    const keys = await subKeys(v.password, salt);

    const MAGIC3 = te.encode('TIDE3');
    const iv1 = unhex(v.iv1Hex), iv2 = unhex(v.iv2Hex);
    const header = concatBytes([MAGIC3, salt.slice(0, 16), iv1, iv2]);
    const plain = unb64(v.plainB64);

    // drift 独立验证（drift1 密钥）
    const dOut = drift(plain, keys.drift1);

    // 完整封印
    const d = drift(te.encode(String(v.plainText !== undefined ? v.plainText : td.decode(plain))), keys.drift1);
    const c1 = await aesGcm(keys.aes1, iv1, d, header, true);
    const c1d = drift(c1, keys.drift2);
    const c2 = await aesGcm(keys.aes2, iv2, c1d, header, true);
    const seal = concatBytes([header, c2]);

    // 解封回验
    const c1d2 = await aesGcm(keys.aes2, iv2, c2, header, false);
    const c12 = undrift(c1d2, keys.drift2);
    const d2 = await aesGcm(keys.aes1, iv1, c12, header, false);
    const rt = td.decode(undrift(d2, keys.drift1));

    const out = {
        aes1: hex(keys.aes1), aes2: hex(keys.aes2), drift1: hex(keys.drift1), drift2: hex(keys.drift2),
        driftOutHex: hex(dOut),
        sealB64: b64(seal),
        roundTripOk: rt === (v.plainText !== undefined ? v.plainText : td.decode(plain))
    };
    fs.writeFileSync('verify_out.json', JSON.stringify(out, null, 1));
    console.log('JS side done. roundTripOk=', out.roundTripOk);
})().catch(e => { console.error(e); process.exit(1); });
