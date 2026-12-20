import { describe, expect, it } from 'vitest'
import { panelCameraPadding } from './panelCameraPadding'

const desktop = { left: 0, right: 1200, top: 0, bottom: 800, width: 1200, height: 800 }

describe('panelCameraPadding', () => {
  it('pads the right edge when the panel covers the right side', () => {
    expect(panelCameraPadding(desktop, { left: 820, top: 20 })).toEqual({
      top: 0,
      right: 380,
      bottom: 0,
      left: 0,
    })
  })

  it('pads the bottom edge when the panel covers the lower map', () => {
    const mobile = { left: 0, right: 390, top: 0, bottom: 800, width: 390, height: 800 }
    expect(panelCameraPadding(mobile, { left: 12, top: 470 })).toEqual({
      top: 0,
      right: 0,
      bottom: 330,
      left: 0,
    })
  })
})
