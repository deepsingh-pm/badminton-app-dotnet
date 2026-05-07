import { useEffect, useState } from 'react'

type HealthState =
  | { kind: 'loading' }
  | { kind: 'ok'; status: string }
  | { kind: 'error'; message: string }

export default function App() {
  const [health, setHealth] = useState<HealthState>({ kind: 'loading' })

  useEffect(() => {
    let cancelled = false
    fetch('/api/health')
      .then(async (res) => {
        if (!res.ok) throw new Error(`HTTP ${res.status}`)
        return (await res.json()) as { status: string }
      })
      .then((data) => {
        if (!cancelled) setHealth({ kind: 'ok', status: data.status })
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setHealth({
            kind: 'error',
            message: err instanceof Error ? err.message : String(err),
          })
      })
    return () => {
      cancelled = true
    }
  }, [])

  return (
    <main className="min-h-screen flex items-center justify-center bg-slate-950 text-slate-100">
      <div className="max-w-md w-full p-8 rounded-2xl border border-slate-800 bg-slate-900 shadow-2xl space-y-4">
        <h1 className="text-3xl font-semibold tracking-tight">
          Badminton Tournament
        </h1>
        <p className="text-slate-400 text-sm">
          ASP.NET Core + React + TypeScript + Vite + Tailwind
        </p>
        <div className="pt-2 border-t border-slate-800">
          <div className="text-xs uppercase tracking-wider text-slate-500 mb-1">
            API health
          </div>
          {health.kind === 'loading' && (
            <div className="text-slate-400">Checking…</div>
          )}
          {health.kind === 'ok' && (
            <div className="text-emerald-400 font-mono">
              status: {health.status}
            </div>
          )}
          {health.kind === 'error' && (
            <div className="text-rose-400 font-mono">
              error: {health.message}
            </div>
          )}
        </div>
      </div>
    </main>
  )
}
