import { useState, type FormEvent } from 'react';
import { api, type SearchHit } from '../lib/api';

/**
 * Playground do RAG: mostra exatamente o que a busca vetorial devolve, sem LLM.
 * Útil para entender (e depurar) por que o agente respondeu o que respondeu.
 */
export function SearchView() {
  const [q, setQ] = useState('latência alta na API de pagamentos');
  const [k, setK] = useState(4);
  const [hits, setHits] = useState<SearchHit[] | null>(null);
  const [ms, setMs] = useState<number | null>(null);

  async function run(e?: FormEvent) {
    e?.preventDefault();
    const t0 = performance.now();
    setHits(await api.search(q, k));
    setMs(Math.round(performance.now() - t0));
  }

  return (
    <div className="search">
      <form className="card search-bar" onSubmit={run}>
        <input value={q} onChange={e => setQ(e.target.value)} placeholder="Busca semântica…" />
        <label className="mono">top-k
          <input type="range" min={1} max={10} value={k} onChange={e => setK(+e.target.value)} /> {k}
        </label>
        <button>Buscar</button>
      </form>
      <p className="mono muted explain">
        SELECT … ORDER BY embedding &lt;=&gt; $query LIMIT {k}  ·  similaridade = 1 − distância de cosseno
        {ms !== null && <> · {ms} ms</>}
      </p>
      <div className="hits">
        {hits?.map(h => (
          <article key={h.source} className="card hit">
            <div className="hit-head">
              <span className="mono">{h.source}</span>
              <span className="score mono">{h.score.toFixed(4)}</span>
            </div>
            <div className="bar"><i style={{ width: `${Math.max(0, h.score) * 100}%` }} /></div>
            <p>{h.text}</p>
          </article>
        ))}
        {hits?.length === 0 && <p className="muted">Nenhum trecho encontrado. Envie documentos na aba Documentos.</p>}
      </div>
    </div>
  );
}
