import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { niceScale } from './scale'

export interface ChartSeries {
  name: string
  /** A CSS color, a custom property of the report (var(--series-1)). */
  color: string
  values: number[]
}

interface ColumnChartProps {
  /** Accessible name of the chart. */
  title: string
  /** Full label of every column, for the tooltip (01.03.2027, березень 2027). */
  labels: string[]
  /** Short label under the axis (01.03, бер.). */
  ticks: string[]
  /** Stacked from the baseline up; one series is a plain column chart. */
  series: ChartSeries[]
  /** Fixed top of the scale (100 for percentages); otherwise a round number above the highest column. */
  max?: number
  format: (value: number) => string
  /** Values of the axis; by default the same as in the tooltip. */
  formatAxis?: (value: number, top: number) => string
  /** A second line of the tooltip for a column, for example «403 з 620 номеро-ночей». */
  details?: (index: number) => string | null
}

const plotHeight = 200
const axisBand = 26
const axisWidth = 64
const topPad = 8
const barMax = 24
const gap = 2
const radius = 4

/** A column with a rounded data end and a square end at the baseline. */
function columnPath(x: number, y: number, width: number, height: number, rounded: boolean): string {
  const r = rounded ? Math.min(radius, width / 2, height) : 0
  return [
    `M${x},${y + height}`,
    `V${y + r}`,
    r ? `Q${x},${y} ${x + r},${y}` : '',
    `H${x + width - r}`,
    r ? `Q${x + width},${y} ${x + width},${y + r}` : '',
    `V${y + height}`,
    'Z',
  ].join(' ')
}

function useWidth(fallback: number) {
  const ref = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(fallback)
  useEffect(() => {
    const element = ref.current
    if (!element || typeof ResizeObserver === 'undefined') {
      return
    }

    const observer = new ResizeObserver(([entry]) => setWidth(Math.max(240, Math.floor(entry.contentRect.width))))
    observer.observe(element)
    return () => observer.disconnect()
  }, [])
  return [ref, width] as const
}

/**
 * Columns over time on one axis: thin marks with a 2px gap between neighbours and between stacked parts, hairline
 * grid, a tooltip on hover and on the arrow keys. The same figures are in the table view of the report.
 */
export function ColumnChart({ title, labels, ticks, series, max, format, formatAxis, details }: ColumnChartProps) {
  const [ref, width] = useWidth(720)
  const [active, setActive] = useState<number | null>(null)
  const [keyboard, setKeyboard] = useState(false)

  const count = labels.length
  const totals = labels.map((_, i) => series.reduce((sum, s) => sum + (s.values[i] ?? 0), 0))
  const { top, step } = max !== undefined ? { top: max, step: max / 4 } : niceScale(Math.max(0, ...totals))
  const plotWidth = width - axisWidth
  const band = count > 0 ? plotWidth / count : plotWidth
  const barWidth = Math.max(1, Math.min(barMax, band - gap))
  const y = (value: number) => topPad + plotHeight - (value / top) * plotHeight
  const lines = Array.from({ length: Math.round(top / step) + 1 }, (_, i) => i * step)
  const tickEvery = Math.max(1, Math.ceil(count / Math.max(1, Math.floor(plotWidth / 52))))
  const axis = formatAxis ?? ((value: number) => format(value))

  function onKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    const moves: Record<string, number> = { ArrowRight: 1, ArrowLeft: -1, Home: -count, End: count }
    if (event.key in moves) {
      event.preventDefault()
      setKeyboard(true)
      setActive((current) => Math.min(count - 1, Math.max(0, (current ?? -1) + moves[event.key])))
    }
  }

  // The tooltip sits at the top of the plot beside the column, on the side with more room.
  const columnX = active === null ? 0 : axisWidth + band * active + band / 2
  const onRight = columnX < width / 2
  const tooltipStyle = onRight
    ? { left: columnX + barWidth / 2 + 8, top: topPad + 12 }
    : { right: width + 16 - (columnX - barWidth / 2 - 8), top: topPad + 12 }
  return (
    <div
      ref={ref}
      className="chart"
      tabIndex={0}
      role="group"
      aria-label={`${title}. Стрілки вліво і вправо показують значення; усі значення є в таблиці.`}
      onKeyDown={onKeyDown}
      onFocus={() => {
        setKeyboard(true)
        setActive((current) => current ?? 0)
      }}
      onBlur={() => {
        setActive(null)
        setKeyboard(false)
      }}
    >
      {series.length > 1 ? (
        <ul className="legend">
          {series.map((s) => (
            <li key={s.name}>
              <span className="legend-swatch" style={{ background: s.color }} aria-hidden="true" />
              {s.name}
            </li>
          ))}
        </ul>
      ) : null}
      <svg width={width} height={topPad + plotHeight + axisBand} aria-hidden="true">
        {lines.map((value) => (
          <g key={value}>
            <line className="chart-grid" x1={axisWidth} x2={width} y1={y(value)} y2={y(value)} />
            <text className="chart-axis" x={axisWidth - 8} y={y(value)} dy="0.32em" textAnchor="end">
              {axis(value, top)}
            </text>
          </g>
        ))}
        {labels.map((_, i) => {
          const x = axisWidth + band * i + (band - barWidth) / 2
          let base = 0
          const parts = series
            .map((s) => ({ color: s.color, value: s.values[i] ?? 0 }))
            .filter((part) => part.value > 0)
          return (
            <g key={i} className={active === i ? 'chart-column active' : 'chart-column'}>
              {parts.map((part, p) => {
                const bottom = y(base)
                base += part.value
                const last = p === parts.length - 1
                // The part below another one leaves a 2px gap of the surface under it.
                const height = Math.max(0, bottom - y(base) - (last ? 0 : gap))
                return height > 0 ? (
                  <path key={p} d={columnPath(x, bottom - height, barWidth, height, last)} fill={part.color} />
                ) : null
              })}
              <rect
                className="chart-hit"
                x={axisWidth + band * i}
                y={topPad}
                width={band}
                height={plotHeight}
                onPointerEnter={() => {
                  setKeyboard(false)
                  setActive(i)
                }}
                onPointerLeave={() => setActive((current) => (current === i ? null : current))}
              />
              {i % tickEvery === 0 ? (
                <text className="chart-axis" x={axisWidth + band * i + band / 2} y={topPad + plotHeight + 18} textAnchor="middle">
                  {ticks[i]}
                </text>
              ) : null}
            </g>
          )
        })}
        <line className="chart-baseline" x1={axisWidth} x2={width} y1={y(0)} y2={y(0)} />
      </svg>
      {active !== null ? (
        <div
          className="chart-tooltip"
          role={keyboard ? 'status' : undefined}
          style={tooltipStyle}
        >
          {series.length > 1 ? (
            <>
              {series.map((s) => (
                <div key={s.name} className="chart-tooltip-row">
                  <span className="chart-tooltip-key" style={{ background: s.color }} />
                  <strong>{format(s.values[active] ?? 0)}</strong> <span className="muted">{s.name}</span>
                </div>
              ))}
              <div className="chart-tooltip-row">
                <strong>{format(totals[active])}</strong> <span className="muted">разом</span>
              </div>
            </>
          ) : (
            <strong className="chart-tooltip-value">{format(totals[active])}</strong>
          )}
          {details?.(active) ? <div className="muted small">{details(active)}</div> : null}
          <div className="muted small">{labels[active]}</div>
        </div>
      ) : null}
    </div>
  )
}
