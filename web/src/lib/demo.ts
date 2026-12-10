import type { AgentEvent, AtlasApi, DocumentInfo, SearchHit } from './api';

// Dados e respostas simulados para o modo demo (sem backend).
const sleep = (ms: number) => new Promise(r => setTimeout(r, ms));
const now = Date.now();
const ago = (s: number) => new Date(now - s * 1000).toISOString();

const docs: DocumentInfo[] = [
  { id: 'a1f0c2e4-0001-4000-8000-000000000001', title: 'ADR-001: Kafka para eventos de domínio e RabbitMQ para comandos', status: 'Indexed', chunkCount: 4, createdAt: ago(900), indexedAt: ago(898) },
  { id: 'a1f0c2e4-0002-4000-8000-000000000002', title: 'ADR-002: pgvector como banco vetorial da base de conhecimento', status: 'Indexed', chunkCount: 5, createdAt: ago(890), indexedAt: ago(888) },
  { id: 'a1f0c2e4-0003-4000-8000-000000000003', title: 'Guia de code review do time', status: 'Indexed', chunkCount: 4, createdAt: ago(880), indexedAt: ago(879) },
  { id: 'a1f0c2e4-0004-4000-8000-000000000004', title: 'Onboarding: time de backend', status: 'Indexed', chunkCount: 3, createdAt: ago(870), indexedAt: ago(869) },
  { id: 'a1f0c2e4-0005-4000-8000-000000000005', title: 'Runbook: latência alta na API de pagamentos', status: 'Indexed', chunkCount: 4, createdAt: ago(860), indexedAt: ago(858) },
  { id: 'a1f0c2e4-0006-4000-8000-000000000006', title: 'Postmortem: fila de liquidação parada (nov/2026)', status: 'Indexing', chunkCount: 0, createdAt: ago(3) },
];

const hits: SearchHit[] = [
  { documentId: docs[4].id, title: docs[4].title, position: 2, score: 0.8731, source: `${docs[4].title}#2`,
    text: 'Mitigação\nSe o pool estiver esgotado, aumente temporariamente o tamanho do pool para 80 e reinicie as réplicas uma de cada vez. Se o provedor de câmbio estiver lento, ative a feature flag fx-cache-fallback, que usa a última cotação válida por até 10 minutos.' },
  { documentId: docs[4].id, title: docs[4].title, position: 1, score: 0.8412, source: `${docs[4].title}#1`,
    text: 'Diagnóstico\nPrimeiro verifique o dashboard de conexões do PostgreSQL: pool esgotado é a causa mais comum. Depois verifique o lag do consumer group de liquidação no Kafka.' },
  { documentId: docs[4].id, title: docs[4].title, position: 0, score: 0.7905, source: `${docs[4].title}#0`,
    text: 'Sintomas\nO alerta PaymentsApiLatencyHigh dispara quando a latência p95 passa de 800 ms por 5 minutos.' },
  { documentId: docs[0].id, title: docs[0].title, position: 3, score: 0.6118, source: `${docs[0].title}#3`,
    text: 'Consequências\nTodo consumidor deve ser idempotente, porque as duas plataformas entregam pelo menos uma vez.' },
];

const answer = `O alerta **PaymentsApiLatencyHigh** dispara quando o p95 passa de 800 ms por 5 minutos [Runbook: latência alta na API de pagamentos#0].

1. **Diagnóstico:** comece pelo pool de conexões do PostgreSQL (causa mais comum), depois o lag do consumer group de liquidação no Kafka e, por fim, a latência do provedor de câmbio [Runbook: latência alta na API de pagamentos#1].
2. **Mitigação:** pool esgotado → aumente para 80 e reinicie as réplicas uma de cada vez. Câmbio lento → ative a flag \`fx-cache-fallback\` (última cotação válida por até 10 min) [Runbook: latência alta na API de pagamentos#2].
3. **Nunca** desative a validação de idempotência para ganhar desempenho: isso pode duplicar transferências.`;

export const demoApi: AtlasApi = {
  async listDocuments() { await sleep(150); return docs; },
  async upload() { await sleep(300); return { id: crypto.randomUUID() }; },
  async search() { await sleep(250); return hits; },
  async chat(_messages, onEvent) {
    const emit = async (e: AgentEvent, ms: number) => { await sleep(ms); onEvent(e); };
    await emit({ type: 'tools', data: ['search_knowledge', 'list_documents', 'get_document'] }, 120);
    await emit({ type: 'llm', data: { model: 'gpt-4o-mini', round: 1, ms: 612, wantsTools: true } }, 600);
    await emit({ type: 'tool_call', data: { id: 'call_1', name: 'search_knowledge', arguments: '{"query":"latência alta na API de pagamentos","topK":4}' } }, 80);
    await emit({ type: 'tool_result', data: { id: 'call_1', name: 'search_knowledge', ms: 38, output: JSON.stringify(hits.map(h => ({ source: h.source, score: h.score, text: h.text.slice(0, 90) + '…' }))) } }, 300);
    await emit({ type: 'llm', data: { model: 'gpt-4o-mini', round: 2, ms: 1840, wantsTools: false } }, 900);
    await emit({ type: 'answer', data: { content: answer } }, 50);
    await emit({ type: 'done', data: {} }, 10);
  },
};
