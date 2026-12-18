import type { Map as LibreMap } from 'maplibre-gl'
import type { VehicleMode } from './routeMode'

const ICON_SIZE = 64

/** Map image id for a vehicle mode. */
export function modeIconId(mode: VehicleMode): string {
  return `vehicle-mode-${mode}`
}

const MODE_SVG: Record<VehicleMode, string> = {
  bus: svg(`
    <rect x="14" y="10" width="36" height="38" rx="8" fill="#fff"/>
    <circle cx="22" cy="50" r="5" fill="#fff"/>
    <circle cx="42" cy="50" r="5" fill="#fff"/>
  `),
  tram: svg(`
    <rect x="28" y="6" width="8" height="8" rx="1" fill="#fff"/>
    <rect x="16" y="12" width="32" height="36" rx="6" fill="#fff"/>
    <rect x="18" y="50" width="28" height="5" rx="1" fill="#fff"/>
  `),
  metro: svg(`
    <rect x="8" y="16" width="48" height="28" rx="12" fill="#fff"/>
    <circle cx="22" cy="50" r="5" fill="#fff"/>
    <circle cx="42" cy="50" r="5" fill="#fff"/>
  `),
  rail: svg(`
    <polygon points="12,30 32,8 52,30" fill="#fff"/>
    <rect x="12" y="26" width="40" height="22" rx="3" fill="#fff"/>
    <rect x="14" y="50" width="36" height="4" rx="1" fill="#fff"/>
  `),
  ferry: svg(`
    <rect x="24" y="12" width="16" height="12" rx="2" fill="#fff"/>
    <path d="M8 34 L18 20 H46 L56 34 Z" fill="#fff"/>
    <path d="M6 40 Q32 52 58 40 L54 48 Q32 58 10 48 Z" fill="#fff"/>
  `),
}

function svg(body: string): string {
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${ICON_SIZE}" height="${ICON_SIZE}" viewBox="0 0 64 64">${body}</svg>`
}

/** Inline SVG markup for legend / filter chips (currentColor). */
export function modeGlyphSvg(mode: VehicleMode): string {
  return MODE_SVG[mode].replaceAll('#fff', 'currentColor')
}

/** Registers SDF mode icons on the MapLibre map once the style is ready. */
export async function ensureVehicleModeIcons(map: LibreMap): Promise<void> {
  await Promise.all(
    (Object.keys(MODE_SVG) as VehicleMode[]).map(async (mode) => {
      const id = modeIconId(mode)
      if (map.hasImage(id)) {
        return
      }
      const image = await rasterizeSvg(MODE_SVG[mode])
      if (!map.hasImage(id)) {
        map.addImage(id, image, { sdf: true, pixelRatio: 2 })
      }
    }),
  )
}

function loadSvgImage(svgMarkup: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const image = new Image(ICON_SIZE, ICON_SIZE)
    image.onload = () => resolve(image)
    image.onerror = () => reject(new Error('Failed to load vehicle mode icon'))
    image.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgMarkup)}`
  })
}

async function rasterizeSvg(svgMarkup: string): Promise<ImageData> {
  const image = await loadSvgImage(svgMarkup)
  const canvas = document.createElement('canvas')
  canvas.width = ICON_SIZE
  canvas.height = ICON_SIZE
  const context = canvas.getContext('2d')
  if (!context) {
    throw new Error('Failed to rasterize vehicle mode icon')
  }
  context.drawImage(image, 0, 0, ICON_SIZE, ICON_SIZE)
  return context.getImageData(0, 0, ICON_SIZE, ICON_SIZE)
}
