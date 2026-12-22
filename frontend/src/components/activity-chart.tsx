import { Bar, BarChart, CartesianGrid, Legend, Tooltip, XAxis, YAxis } from 'recharts'
import { Link } from 'react-router-dom'
import { Card, Table } from './ui'

type Series = { key: string; label: string; color: string }
type Point = { label: string; id?: string; [key: string]: string | number | undefined }

export function ActivityChart({ title, data, series, formatValue, reportLink }: {
  title: string; data: Point[]; series: Series[]; formatValue?: (value: number) => string; reportLink?: string
}) {
  return <Card className="workspace-card report-panel">
    <h2>{title}</h2>
    {reportLink && <Link className="text-link" to={reportLink}>Open accounting report</Link>}
    {data.length ? <>
      <div aria-hidden="true" className="report-chart">
        <BarChart responsive width="100%" height={245} data={data} accessibilityLayer={false} margin={{ top: 10, right: 10 }}>
          <CartesianGrid vertical={false} stroke="#e2e8f0" />
          <XAxis dataKey="label" minTickGap={16} tickLine={false} tick={{ fontSize: 11 }} />
          <YAxis allowDecimals={!!formatValue} width={formatValue ? 65 : 38} tickLine={false} tick={{ fontSize: 11 }} />
          <Tooltip cursor={{ fill: '#f0f5fb' }} formatter={formatValue ? value => formatValue(Number(value)) : undefined} />
          <Legend iconSize={9} />
          {series.map(value => <Bar key={value.key} dataKey={value.key} name={value.label} fill={value.color} isAnimationActive={false} />)}
        </BarChart>
      </div>
      <details><summary>View chart data</summary>
        <div className="table-scroll" role="region" aria-label={title + ' data'} tabIndex={0}><Table>
          <thead><tr><th scope="col">Period or status</th>{series.map(value => <th scope="col" key={value.key}>{value.label}</th>)}</tr></thead>
          <tbody>{data.map(point => <tr key={point.id ?? point.label}><th scope="row">{point.label}</th>
            {series.map(value => <td key={value.key}>{formatValue ? formatValue(Number(point[value.key] ?? 0)) : point[value.key] ?? 0}</td>)}
          </tr>)}</tbody>
        </Table></div>
      </details>
    </> : <p>No activity for this selection.</p>}
  </Card>
}

const dates = new Intl.DateTimeFormat('en-PH', { month: 'short', day: 'numeric', timeZone: 'UTC' })
export const chartDate = (value: string) => dates.format(new Date(value + 'T00:00:00Z'))
