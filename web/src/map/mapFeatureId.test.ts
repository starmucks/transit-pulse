import { describe, expect, it } from 'vitest'
import { mapFeatureId } from './mapFeatureId'

describe('mapFeatureId', () => {
  it('keeps Helsinki operator/vehicle ids distinct', () => {
    const first = mapFeatureId('vehicle:22/1528')
    const second = mapFeatureId('vehicle:22/1353')
    expect(first).toBeGreaterThan(0)
    expect(second).toBeGreaterThan(0)
    expect(first).not.toBe(second)
    expect(Number.isInteger(first)).toBe(true)
    expect(mapFeatureId('vehicle:22/1528')).toBe(first)
  })
})
