export type CameraBox = {
  left: number
  right: number
  top: number
  bottom: number
  width: number
  height: number
}

export type CameraPadding = {
  top: number
  right: number
  bottom: number
  left: number
}

export const NO_CAMERA_PADDING: CameraPadding = { top: 0, right: 0, bottom: 0, left: 0 }

/**
 * Keep the focused point in the free map area beside or above the side panel.
 * Desktop panels sit on the right; narrow layouts stack the panel along the bottom.
 */
export function panelCameraPadding(viewport: CameraBox, panel: Pick<CameraBox, 'left' | 'top'>): CameraPadding {
  const freeWidth = Math.max(0, panel.left - viewport.left)
  const freeHeight = Math.max(0, panel.top - viewport.top)
  if (freeWidth * viewport.height > freeHeight * viewport.width) {
    return { top: 0, right: Math.max(0, viewport.right - panel.left), bottom: 0, left: 0 }
  }
  return { top: 0, right: 0, bottom: Math.max(0, viewport.bottom - panel.top), left: 0 }
}
