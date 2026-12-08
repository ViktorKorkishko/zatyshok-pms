/** 1, 2, 2.5 or 5 times a power of ten: the step of the scale with about four lines. */
export function niceScale(highest: number, lines = 4): { top: number; step: number } {
  if (highest <= 0) {
    return { top: lines, step: 1 }
  }

  const raw = highest / lines
  const power = 10 ** Math.floor(Math.log10(raw))
  const step = [1, 2, 2.5, 5, 10].map((n) => n * power).find((n) => n >= raw) ?? 10 * power
  return { top: Math.ceil(highest / step) * step, step }
}
