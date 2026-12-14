import { Resvg } from '@resvg/resvg-js'
import { PNG } from 'pngjs'
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

// Writes the PNGs to dir/png/, the .ico files and favicon.svg from the SVGs in dir, then refreshes the copies other folders keep
// (paths relative to dir).
export function render(dir, { pngs, icos, faviconSvg, copies = {} }) {
  const src = name => readFileSync(join(dir, name))
  const out = name => join(dir, 'png', name)
  mkdirSync(join(dir, 'png'), { recursive: true })

  for (const [name, [svg, px, opaque]] of Object.entries(pngs)) {
    const data = supersample(src(svg), px)
    writeFileSync(out(name), PNG.sync.write({ width: px, height: px, data }, opaque ? { colorType: 2 } : {}))
  }

  // An .ico is a 6-byte header, a 16-byte entry per image, then the PNGs themselves. A size byte of 0 means 256.
  for (const [file, names] of Object.entries(icos)) {
    const images = names.map(name => readFileSync(out(name)))
    const header = Buffer.alloc(6 + 16 * images.length)
    header.writeUInt16LE(1, 2)
    header.writeUInt16LE(images.length, 4)
    let offset = header.length
    images.forEach((png, i) => {
      const px = pngs[names[i]][1] & 0xff
      const entry = 6 + 16 * i
      header.writeUInt8(px, entry)
      header.writeUInt8(px, entry + 1)
      header.writeUInt16LE(1, entry + 4)
      header.writeUInt16LE(32, entry + 6)
      header.writeUInt32LE(png.length, entry + 8)
      header.writeUInt32LE(offset, entry + 12)
      offset += png.length
    })
    writeFileSync(join(dir, file), Buffer.concat([header, ...images]))
  }

  // Browsers draw an SVG favicon at a single size, so unlike the .ico it can't switch drawings by size;
  // with a dark drawing it switches light to dark instead. Classes carry the folder name so they can't hide
  // anything on a page that inlines the file.
  const cls = dir.split(/[\\/]/).pop()
  const body = svg => src(svg).toString('utf8')
    .replace(/<title>.*?<\/title>/s, '')
    .replace(/^\s*<svg\b[^>]*>/, '')
    .replace(/<\/svg>\s*$/, '')
  const { title, light, dark } = faviconSvg
  writeFileSync(join(dir, 'favicon.svg'),
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><title>${title}</title>` +
    (dark
      ? `<style>.${cls}-fav-d{display:none}@media (prefers-color-scheme:dark){.${cls}-fav-l{display:none}.${cls}-fav-d{display:inline}}</style>` +
        `<g class="${cls}-fav-l">${body(light)}</g>` +
        `<g class="${cls}-fav-d">${body(dark)}</g>`
      : body(light)) +
    '</svg>\n')

  for (const [to, from] of Object.entries(copies)) copyFileSync(join(dir, from), join(dir, to))
}

// resvg smooths edges with only a few coverage levels, which shows as steps on the books' slightly tilted edges at icon
// sizes. Drawing k times larger and averaging each k x k block gives a smooth ramp. resvg's pixels are premultiplied.
function supersample(svg, px) {
  const k = Math.max(1, Math.min(8, Math.floor(2048 / px)))
  const big = new Resvg(svg, { fitTo: { mode: 'width', value: px * k } }).render()
  const w = big.width, src = big.pixels, out = Buffer.alloc(px * px * 4)
  for (let y = 0; y < px; y++) {
    for (let x = 0; x < px; x++) {
      let r = 0, g = 0, b = 0, a = 0
      for (let dy = 0; dy < k; dy++) {
        for (let dx = 0; dx < k; dx++) {
          const i = ((y * k + dy) * w + x * k + dx) * 4
          r += src[i]; g += src[i + 1]; b += src[i + 2]; a += src[i + 3]
        }
      }
      const o = (y * px + x) * 4
      if (a) { out[o] = Math.round(255 * r / a); out[o + 1] = Math.round(255 * g / a); out[o + 2] = Math.round(255 * b / a) }
      out[o + 3] = Math.round(a / (k * k))
    }
  }
  return out
}
