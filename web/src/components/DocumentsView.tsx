import { useEffect, useState, type FormEvent } from 'react';
import { api, type DocumentInfo } from '../lib/api';

export function DocumentsView() {
  const [docs, setDocs] = useState<DocumentInfo[]>([]);
  const [title, setTitle] = useState('');
  const [content, setContent] = useState('');
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Polling a cada 2s enquanto houver documento em processamento.
  // (Alternativa: SSE como no projeto Aegis. Aqui o polling é suficiente e mais simples.)
  useEffect(() => {
    let alive = true;
    const load = async () => {
      try { const list = await api.listDocuments(); if (alive) setDocs(list); } catch { /* tenta no próximo ciclo */ }
    };
    load();
    const id = setInterval(load, 2000);
    return () => { alive = false; clearInterval(id); };
  }, []);

  async function onFile(file: File) {
    setTitle(file.name.replace(/\.(md|txt)$/i, ''));
    setContent(await file.text());
  }

  async function submit(e: FormEvent) {
    e.preventDefault();
    setSending(true);
    setError(null);
    try {
      await api.upload(title, content);
      setTitle(''); setContent('');
      setDocs(await api.listDocuments());
    } catch (err) {
      setError((err as Error).message);
    } finally {
      setSending(false);
    }
  }

  const total = docs.reduce((s, d) => s + d.chunkCount, 0);

  return (
    <div className="docs">
      <section className="card">
        <h2>Enviar documento</h2>
        <p className="muted">O upload responde <code>202 Accepted</code> na hora. A indexação acontece de forma assíncrona:
          API → <b>Kafka</b> → Ingestion Worker → chunks + embeddings → <b>pgvector</b>.</p>
        <form onSubmit={submit}>
          <input placeholder="Título" value={title} onChange={e => setTitle(e.target.value)} />
          <textarea placeholder="Conteúdo em Markdown ou texto…" rows={8} value={content} onChange={e => setContent(e.target.value)} />
          <div className="row">
            <label className="file">📎 Carregar .md / .txt
              <input type="file" accept=".md,.txt" hidden onChange={e => e.target.files?.[0] && onFile(e.target.files[0])} />
            </label>
            <button disabled={sending || !title.trim() || !content.trim()}>{sending ? 'Enviando…' : 'Indexar →'}</button>
          </div>
          {error && <p className="error">{error}</p>}
        </form>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>Base de conhecimento</h2>
          <span className="mono muted">{docs.length} documentos · {total} trechos vetorizados</span>
        </div>
        <table>
          <thead><tr><th>Documento</th><th>Status</th><th>Trechos</th><th>Indexado</th></tr></thead>
          <tbody>
            {docs.map(d => (
              <tr key={d.id}>
                <td>{d.title}{d.error && <div className="error mono">{d.error}</div>}</td>
                <td><span className={`status ${d.status}`}>{d.status}</span></td>
                <td className="mono">{d.chunkCount}</td>
                <td className="mono muted">{d.indexedAt ? new Date(d.indexedAt).toLocaleTimeString() : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </div>
  );
}
