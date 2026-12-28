// Generuje proste ikony PNG (bez zewnętrznych bibliotek): oliwkowo-grafitowe tło + jasna nuta.
import { deflateSync } from 'node:zlib'
import { mkdirSync, writeFileSync } from 'node:fs'

const crcTable = Array.from({ length: 256 }, (_, n) => {
  let c = n
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1
  return c >>> 0
})
const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 255] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0 }
const chunk = (type, data) => {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length)
  const td = Buffer.concat([Buffer.from(type), data])
  const c = Buffer.alloc(4); c.writeUInt32BE(crc(td))
  return Buffer.concat([len, td, c])
}

function icon(size) {
  const px = (x, y) => {
    const u = x / size, v = y / size
    // tło: gradient grafit -> oliwka
    const t = (u + v) / 2
    let r = 42 + (111 - 42) * t, g = 47 + (127 - 47) * t, b = 43 + (72 - 43) * t
    // nuta: dwie główki + laska + chorągiewka (współrzędne względne)
    const head = (cx, cy) => ((u - cx) / 0.11) ** 2 + ((v - cy) / 0.085) ** 2 <= 1
    const inNote =
      head(0.36, 0.68) || head(0.66, 0.6) ||
      (u >= 0.43 && u <= 0.47 && v >= 0.27 && v <= 0.68) ||
      (u >= 0.73 && u <= 0.77 && v >= 0.19 && v <= 0.6) ||
      (u >= 0.43 && u <= 0.77 && v >= 0.19 + (0.77 - u) * 0.25 && v <= 0.29 + (0.77 - u) * 0.25)
    if (inNote) { r = 225; g = 234; b = 190 }
    return [r | 0, g | 0, b | 0]
  }
  const raw = Buffer.alloc((size * 3 + 1) * size)
  for (let y = 0; y < size; y++) {
    raw[y * (size * 3 + 1)] = 0
    for (let x = 0; x < size; x++) {
      const [r, g, b] = px(x, y)
      const o = y * (size * 3 + 1) + 1 + x * 3
      raw[o] = r; raw[o + 1] = g; raw[o + 2] = b
    }
  }
  const ihdr = Buffer.alloc(13)
  ihdr.writeUInt32BE(size, 0); ihdr.writeUInt32BE(size, 4)
  ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))])
}

mkdirSync('public/icons', { recursive: true })
writeFileSync('public/icons/icon-192.png', icon(192))
writeFileSync('public/icons/icon-512.png', icon(512))
writeFileSync('public/icons/apple-touch-icon.png', icon(180))
console.log('Ikony wygenerowane w public/icons')
