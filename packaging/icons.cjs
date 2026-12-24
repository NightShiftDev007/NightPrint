// Optional asset rebuild: run with Node.js and sharp. No Node dependency at app build time.
const fs = require('node:fs');
const path = require('node:path');
const sharp = require('sharp');
const assets = path.resolve(__dirname, '../prototypes/Argus/Assets');
const sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

// Small Win32 icons use bottom-up BGRA plus a DWORD-aligned transparency mask.
function dib(rgba, size) {
    const stride = Math.ceil(size / 32) * 4;
    const data = Buffer.alloc(40 + rgba.length + stride * size);
    data.writeUInt32LE(40, 0);
    data.writeUInt32LE(size, 4);
    data.writeUInt32LE(size * 2, 8);
    data.writeUInt16LE(1, 12);
    data.writeUInt16LE(32, 14);
    data.writeUInt32LE(rgba.length, 20);
    for (let y = 0; y < size; y++) {
        for (let x = 0; x < size; x++) {
            const src = ((size - y - 1) * size + x) * 4;
            const dst = 40 + (y * size + x) * 4;
            data[dst] = rgba[src + 2];
            data[dst + 1] = rgba[src + 1];
            data[dst + 2] = rgba[src];
            data[dst + 3] = rgba[src + 3];
            if (rgba[src + 3] === 0)
                data[40 + rgba.length + y * stride + (x >> 3)] |= 128 >> (x & 7);
        }
    }
    return data;
}

async function build() {
    const directory = Buffer.alloc(6 + 16 * sizes.length);
    directory.writeUInt16LE(1, 2);
    directory.writeUInt16LE(sizes.length, 4);
    const chunks = [directory];
    let offset = directory.length;
    for (const [index, size] of sizes.entries()) {
        const file = size <= 24 ? 'NightPrint-small.svg' : 'NightPrint.svg';
        const icon = sharp(path.join(assets, file), { density: 288 }).resize(size, size).ensureAlpha();
        const frame = size < 64 ? dib(await icon.raw().toBuffer(), size) : await icon.png().toBuffer();
        const slot = 6 + index * 16;
        directory[slot] = directory[slot + 1] = size & 255;
        directory.writeUInt16LE(1, slot + 4);
        directory.writeUInt16LE(32, slot + 6);
        directory.writeUInt32LE(frame.length, slot + 8);
        directory.writeUInt32LE(offset, slot + 12);
        chunks.push(frame);
        offset += frame.length;
        if (size === 20) await icon.clone().png().toFile(path.join(assets, 'NightPrint-small.png'));
        if (size === 256) fs.writeFileSync(path.join(assets, 'NightPrint.png'), frame);
    }
    fs.writeFileSync(path.join(assets, 'NightPrint.ico'), Buffer.concat(chunks));
}
build().catch(error => { console.error(error); process.exitCode = 1; });
