import { useState } from 'react'

const fileName = (p) => p.split('/').pop()
const folder = (p) => p.split('/').slice(0, -1).join('/')
const filters = {
  'All files': () => true,
  'Top 3 risk': (f, i) => i < 3,
  '4+ fixes': (f) => f.fixes >= 4,
}

// Splits a rectangle into boxes sized by number of changes
function treemap(items, x, y, w, h) {
  if (items.length === 1) return [{ ...items[0], x, y, w, h }]
  const total = items.reduce((s, f) => s + f.changes, 0)
  let cut = 1
  let sum = items[0].changes
  while (cut < items.length - 1 && sum + items[cut].changes / 2 < total / 2) sum += items[cut++].changes
  const r = sum / total
  const a = items.slice(0, cut)
  const b = items.slice(cut)
  return w >= h
    ? [...treemap(a, x, y, w * r, h), ...treemap(b, x + w * r, y, w * (1 - r), h)]
    : [...treemap(a, x, y, w, h * r), ...treemap(b, x, y + h * r, w, h * (1 - r))]
}

//reads a Cobertura report into: file path -> (line number -> whether it was)
function parseCoverage(text) {
  const xml = new DOMParser().parseFromString(text, 'text/xml')
  const clean = (p) => p.replaceAll('\\', '/')
  const sources = [...xml.querySelectorAll('source')].map((s) => clean(s.textContent.trim()).replace(/\/$/, ''))
  const report = new Map()
  for (const cls of xml.querySelectorAll('class')) {
    const name = clean(cls.getAttribute('filename') ?? '')
    const absolute = name.startsWith('/') || name.includes(':')
    const paths = absolute || !sources.length ? [name] : sources.map((s) => `${s}/${name}`)
    for (const path of paths) {
      const lines = report.get(path) ?? new Map()
      for (const line of cls.querySelectorAll('line')) {
        const number = line.getAttribute('number')
        lines.set(number, lines.get(number) || Number(line.getAttribute('hits')) > 0)
      }
      report.set(path, lines)
    }
  }
  return report
}

function percentCovered(report, file) {
  if (!report) return null
  const lines = new Map()
  for (const [path, found] of report) {
    if (path === file || path.endsWith('/' + file))
      for (const [number, run] of found) lines.set(number, lines.get(number) || run)
  }
  if (!lines.size) return null
  return Math.round((100 * [...lines.values()].filter(Boolean).length) / lines.size)
}


export default function App() {
  const [url, setUrl] = useState('https://github.com/App-vNext/Polly')
  const [result, setResult] = useState(null)
  const [message, setMessage] = useState('')
  const [loading, setLoading] = useState(false)
  const [selected, setSelected] = useState(null)
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState('All files')

  const [coverage, setCoverage] = useState(null)
  const [number, setNumber]=useState('')
  const [pull, setPull]=useState(null)
  const [pullError, setPullError]=useState('')

  async function checkPull(e) {
    e.preventDefault()
    setPull(null)
    setPullError('')
    try {
      const response=await fetch(`/api/pull?url=${encodeURIComponent(result.url)}&number=${number}`)
      if (!response.ok) throw new Error()
      setPull(await response.json())
    } catch {
      setPullError('Could not load pull request. Check the number, or try again later.')
    }
  }

  async function loadCoverage(e) {
    const file = e.target.files[0]
    if (file) setCoverage(parseCoverage(await file.text()))
  }

  async function analyze(e) {
    e.preventDefault()
    setLoading(true)
    setMessage('')
    setResult(null)
    setSelected(null)
    setCoverage(null)
    setPull(null)
    setPullError('')
    try {
      const response = await fetch('/api/analyze', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ url }),
      })
      if (!response.ok) throw new Error()
      setResult(await response.json())
    } catch {
      setMessage('Could not analyze that repo. Check the link and that the API is running.')
    }
    setLoading(false)
  }

  const files =(result?.files ?? []).slice(0, 10)
  const scores = files.map((f) => f.score)
  const max = Math.max(...scores)
  const min = Math.min(...scores)
  const green = (score) => {
    const t = (score - min) / (max - min || 1)
    return `hsl(125 ${28 + 14 * t}% ${83 - 35 * t}%)`
  }
  const rows = files.filter(filters[filter])
    .filter((f) => f.path.toLowerCase().includes(search.toLowerCase()))
  const current = files.find((f) => f.path === selected)

  return (
    <main>
      <header>
        <h1>PR Risk Map</h1>
        {result && <p>{result.url.replace('https://github.com/', '')}</p>}
      </header>

      <form onSubmit={analyze}>
        <input aria-label="GitHub repo link" value={url} onChange={(e) => setUrl(e.target.value)} />
        <button className="primary" disabled={loading}>{loading ? 'Analyzing...' : 'Analyze'}</button>
      </form>
      {message && <p role="alert">{message}</p>}
      {loading && <p role="status">Reading the commit history...</p>}

      {files.length > 0 && (
        <>
                  <details className="help">
            <summary>How to read this</summary>
            <dl>
              <dt>Changes</dt>
              <dd>How many commits changed this file.</dd>
              <dt>Fixes</dt>
              <dd>How many of those commits looked like bug fixes, based on the commit message.</dd>
              <dt>Score</dt>
              <dd>
                Combines how often the file changed with how often it was fixed. Recent fixes count more.
                The highest possible score is 2. Higher means review it more carefully.
              </dd>
              <dt>Map</dt>
              <dd>Bigger boxes changed more often. Darker green means a higher score.</dd>
            </dl>
            <p>A score is not the chance of a bug. Compare scores only within the same repo.</p>
          </details>
          <h2>Check a pull request</h2>
          <form onSubmit={checkPull}>
            <input type="number" min="1" required placeholder="PR number" aria-label="Pull request number"
              value={number} onChange={(e) => setNumber(e.target.value)} />
            <button className="primary">Check</button>
          </form>
          {pullError && <p role="alert">{pullError}</p>}
          {pull && (
            <table>
              <thead><tr><th>Changed file</th><th>Risk</th><th>Fixes</th></tr></thead>
              <tbody>
                {pull.map((f) => (
                  <tr key={f.path}>
                    <td>{f.path}</td><td>{f.risk}</td><td>{f.fixes ?? 'No data'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          
          <h2>Risk map</h2>
          <div className="map">
            {treemap(files, 0, 0, 160, 100).map((f) => (
              <button
                key={f.path}
                title={f.path}
                className={f.path === selected ? 'tile selected' : 'tile'}
                style={{
                  left: `${f.x / 1.6}%`, top: `${f.y}%`,
                  width: `${f.w / 1.6}%`, height: `${f.h}%`,
                  background: green(f.score),
                }}
                onClick={() => setSelected(f.path)}
              >
                <strong>{fileName(f.path)}</strong>
                <span>Score {f.score}</span>
                <span>{f.changes} changes</span>
              </button>
            ))}
          </div>

          {current && (
            <section className="details">
              <strong>{fileName(current.path)}</strong>
              <p>{current.fixes} of {current.changes} changes were bug fixes.</p>
              <a href={`${result.url}/blob/HEAD/${current.path}`} target="_blank" rel="noreferrer">View code</a>
              <a href={`${result.url}/commits/HEAD/${current.path}`} target="_blank" rel="noreferrer">View history</a>
            </section>
          )}
            <div className="upload">
            <label>
              Add a coverage report (Cobertura XML){' '}
              <input type="file" accept=".xml" onChange={loadCoverage} />
            </label>
            {coverage && !files.some((f) => percentCovered(coverage, f.path) !== null) && (
              <p role="alert">None of these files appear in that report.</p>
            )}
          </div>
          <div className="filters">
            Filter by:
            {Object.keys(filters).map((name) => (
              <button key={name} aria-pressed={filter === name} onClick={() => setFilter(name)}>{name}</button>
            ))}
          </div>
          <input className="search" placeholder="Search files" aria-label="Search files"
            value={search} onChange={(e) => setSearch(e.target.value)} />

          <h2>All ranked files</h2>
          <table>
            <thead>
            <tr><th>File</th><th>Changes</th><th>Fixes</th><th>Score</th><th>Coverage</th></tr>
            </thead>
            <tbody>
              {rows.map((f) => (
                <tr key={f.path} onClick={() => setSelected(f.path)} className={f.path === selected ? 'selected' : ''}>
                  <td>
                    <button className="link" title={f.path}>{fileName(f.path)}</button>
                    <small>{folder(f.path)}</small>
                  </td>
                  <td>{f.changes}</td>
                  <td>{f.fixes}</td>
                  <td>
                    {f.score}
                    <div className="bar" style={{ width: `${(100 * f.score) / max}%` }} />
                  </td>
                 <td>{percentCovered(coverage, f.path) === null ? 'No data' : `${percentCovered(coverage, f.path)}%`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </main>
  )
}