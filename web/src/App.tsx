import { useState } from 'react';
import { ChatView } from './components/ChatView';
import { DocumentsView } from './components/DocumentsView';
import { SearchView } from './components/SearchView';
import { isDemo } from './lib/api';

type Tab = 'chat' | 'docs' | 'search';

const TABS: { id: Tab; label: string; icon: string; hint: string }[] = [
  { id: 'chat', label: 'Copilot', icon: '✦', hint: 'Agente + MCP' },
  { id: 'docs', label: 'Documentos', icon: '▤', hint: 'Kafka → pgvector' },
  { id: 'search', label: 'Busca vetorial', icon: '⌖', hint: 'Playground RAG' },
];

export default function App() {
  const initial = (new URLSearchParams(location.search).get('tab') as Tab) ?? 'chat';
  const [tab, setTab] = useState<Tab>(TABS.some(t => t.id === initial) ? initial : 'chat');

  return (
    <div className="shell">
      <aside>
        <div className="brand"><span>◭</span> Atlas<small>engineering copilot</small></div>
        <nav>
          {TABS.map(t => (
            <button key={t.id} className={tab === t.id ? 'on' : ''} onClick={() => setTab(t.id)}>
              <span className="icon">{t.icon}</span>
              <span>{t.label}<small>{t.hint}</small></span>
            </button>
          ))}
        </nav>
        <div className="mcp-card">
          <span className="mono">MCP SERVER</span>
          <b>atlas-mcp</b>
          <code>http://localhost:8090/mcp</code>
          <ul className="mono">
            <li>search_knowledge</li>
            <li>list_documents</li>
            <li>get_document</li>
          </ul>
        </div>
        {isDemo && <div className="demo mono">modo demo · dados simulados</div>}
      </aside>
      <main>
        {tab === 'chat' && <ChatView />}
        {tab === 'docs' && <DocumentsView />}
        {tab === 'search' && <SearchView />}
      </main>
    </div>
  );
}
