<div align="center">

# ◭ Atlas — Engineering Knowledge Copilot (RAG + MCP)

**Um copiloto de engenharia que responde com base nos ADRs, runbooks e guias do time —
com um servidor MCP em .NET, ingestão via Kafka e busca vetorial no pgvector.**

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![MCP](https://img.shields.io/badge/MCP-C%23%20SDK-111?logo=anthropic)
![React 19](https://img.shields.io/badge/React-19%20%2B%20Vite-61DAFB?logo=react&logoColor=000)
![Kafka](https://img.shields.io/badge/Apache%20Kafka-KRaft-231F20?logo=apachekafka)
![pgvector](https://img.shields.io/badge/PostgreSQL-pgvector%20HNSW-4169E1?logo=postgresql)

![Atlas chat](docs/images/atlas-1.png)


### 🔴 [Demo ao vivo](https://atlas-mcp-beta.vercel.app)

<sub>Frontend em modo demo na Vercel: chat com trace das tools MCP, documentos e busca vetorial, com dados simulados. A arquitetura completa (.NET, mensageria, banco vetorial) roda com <code>docker compose up</code>.</sub>

</div>

> 🇺🇸 **TL;DR for recruiters:** A RAG-based engineering assistant built around the **Model Context Protocol**.
> A **.NET MCP server** exposes the knowledge base as tools (`search_knowledge`, `get_document`, `list_documents`)
> usable by **Claude Desktop, Cursor, or the app itself**. Documents are ingested asynchronously through
> **Kafka** (3 partitions, manual commits, retries + DLQ, idempotent consumer), chunked, embedded and stored in
> **PostgreSQL + pgvector (HNSW, cosine)**. The **ASP.NET Core API** runs an agent that **discovers tools at runtime
> via MCP**, calls them through LLM function calling and **streams its reasoning trace** to a **React 19** UI.

---

## Sumário

1. [O problema](#1-o-problema)
2. [O que é MCP (em 1 minuto)](#2-o-que-é-mcp-em-1-minuto)
3. [Arquitetura](#3-arquitetura)
4. [Como rodar](#4-como-rodar)
5. [Usando o servidor MCP no Claude Desktop / Cursor](#5-usando-o-servidor-mcp-no-claude-desktop--cursor)
6. [Decisões técnicas (ADRs)](#6-decisões-técnicas-adrs)
7. [Pipeline de ingestão com Kafka](#7-pipeline-de-ingestão-com-kafka)
8. [RAG: chunking, embeddings e busca vetorial](#8-rag-chunking-embeddings-e-busca-vetorial)
9. [O agente e o loop de tools](#9-o-agente-e-o-loop-de-tools)
10. [Frontend React](#10-frontend-react)
11. [Estrutura de pastas](#11-estrutura-de-pastas)
12. [API](#12-api)
13. [Testes](#13-testes)
14. [Limitações e próximos passos](#14-limitações-e-próximos-passos)
15. [Perguntas de entrevista (com respostas)](#15-perguntas-de-entrevista-com-respostas)
16. [Atlas × Aegis: comparação de escolhas](#16-atlas--aegis-comparação-de-escolhas)

---

## 1. O problema

Todo time de engenharia acumula conhecimento espalhado: ADRs explicando *por que* algo foi feito, runbooks
para incidentes, guias de processo. Quando o alerta dispara às 3h da manhã, ninguém quer procurar em 40 páginas
de wiki.

O Atlas transforma essa documentação numa **base consultável por linguagem natural**, com **respostas que citam a
fonte** (para você conferir) e um **servidor MCP**, para que essa mesma base possa ser usada direto do Claude, do
Cursor ou de qualquer ferramenta de IA do time — sem cada uma reinventar a integração.

---

## 2. O que é MCP (em 1 minuto)

O **Model Context Protocol** é um protocolo aberto (JSON-RPC 2.0) que padroniza como aplicações de IA se conectam a
ferramentas e dados. Pense num "USB-C para LLMs":

```
   Clientes MCP                         Servidor MCP (este projeto)
 ┌──────────────────┐   tools/list    ┌──────────────────────────┐
 │ Claude Desktop   │ ───────────────►│  atlas-mcp (.NET)         │
 │ Cursor / VS Code │   tools/call    │   • search_knowledge      │──► pgvector
 │ Atlas.Api (nosso)│ ◄───────────────│   • get_document          │
 └──────────────────┘   resultados    │   • list_documents        │
                                      └──────────────────────────┘
```

* **Servidor** expõe *tools* (funções), *resources* (dados) e *prompts*. Cada tool tem nome, descrição e
  **JSON Schema** dos parâmetros — é isso que o LLM lê para decidir quando chamar.
* **Cliente** descobre as tools (`tools/list`) e executa (`tools/call`) quando o LLM pede.
* **Transportes:** `stdio` (o cliente inicia o processo) ou **Streamable HTTP** (servidor remoto). O Atlas suporta os dois.

Sem MCP, a integração "LLM ↔ base de conhecimento" ficaria presa dentro do nosso app. Com MCP, ela vira um
componente reutilizável.

---

## 3. Arquitetura

```mermaid
flowchart LR
    subgraph Clients["Clientes"]
        UI["React 19<br/>Chat · Docs · Busca"]
        CD["Claude Desktop<br/>Cursor"]
    end

    subgraph API["Atlas.Api (ASP.NET Core)"]
        UP["POST /documents<br/>202 Accepted"]
        AG["ChatAgent<br/>loop de tools"]
        GW["McpToolGateway<br/>(cliente MCP)"]
        REC[["Reconciler"]]
    end

    subgraph MCP["Atlas.Mcp (servidor MCP)"]
        T["search_knowledge<br/>get_document<br/>list_documents"]
    end

    subgraph ING["Atlas.Ingestion.Worker (x2)"]
        C["Kafka consumer<br/>chunk → embed → COPY"]
    end

    K{{"Kafka<br/>atlas.documents.uploaded<br/>3 partições"}}
    DLQ{{".dlq"}}
    PG[("PostgreSQL + pgvector<br/>documents · chunks (HNSW)")]
    LLM(["LLM<br/>OpenAI · Ollama · Fake"])

    UI -- upload --> UP --> PG
    UP -- "key = documentId" --> K
    REC -- "republica Queued antigos" --> K
    K --> C --> PG
    C -. "após 3 falhas" .-> DLQ
    UI -- "POST /chat (SSE)" --> AG
    AG <--> LLM
    AG --> GW -- "Streamable HTTP" --> T
    CD -- "stdio / HTTP" --> T
    T --> PG
```

### Sequência de uma pergunta

```mermaid
sequenceDiagram
    autonumber
    participant UI as React
    participant API as Atlas.Api (agente)
    participant MCP as Atlas.Mcp
    participant L as LLM
    participant DB as pgvector

    UI->>API: POST /api/chat {messages}
    API->>MCP: tools/list
    MCP-->>API: [search_knowledge, get_document, list_documents] + JSON Schemas
    API-->>UI: event: tools
    API->>L: system + histórico + tools
    L-->>API: tool_call search_knowledge({"query": "...", "topK": 4})
    API-->>UI: event: tool_call
    API->>MCP: tools/call search_knowledge
    MCP->>DB: ORDER BY embedding <=> $q LIMIT 4
    DB-->>MCP: trechos + score
    MCP-->>API: JSON com trechos
    API-->>UI: event: tool_result (38 ms)
    API->>L: resultados da tool
    L-->>API: resposta com citações [titulo#n]
    API-->>UI: event: answer → event: done
```

---

## 4. Como rodar

Pré-requisito: **Docker**.

```bash
git clone https://github.com/Samyrtenorio/atlas-mcp.git
cd atlas-mcp
docker compose up --build
```

| O quê | Onde |
|---|---|
| UI (React) | http://localhost:5173 |
| API + docs (Scalar) | http://localhost:8080/scalar/v1 |
| Servidor MCP | http://localhost:8090/mcp |
| Kafka UI (tópicos, partições, consumer groups, lag) | http://localhost:8081 |

Na primeira subida, 5 documentos de exemplo (`samples/`) são enviados **pelo mesmo pipeline** de produção
(API → Kafka → worker → pgvector). Em segundos o status muda de `Queued` para `Indexed` na aba Documentos.

Por padrão o LLM é o **`FakeLlmClient`** (sem chave, determinístico). Para usar OpenAI ou Ollama, copie
`.env.example` para `.env` e configure — os mesmos parâmetros do projeto Aegis. Atenção: **o modelo de embedding
define a dimensão do vetor** (`LLM__EMBEDDINGDIMENSIONS`: 1536 para `text-embedding-3-small`, 768 para
`nomic-embed-text`). Trocar de modelo exige recriar a tabela `chunks` e reindexar.

### Modo demo só do frontend (sem backend)

```bash
cd web && npm install && npm run dev:demo
```

Útil para mostrar a interface em qualquer lugar (as imagens deste README foram tiradas assim, do build real).

---

## 5. Usando o servidor MCP no Claude Desktop / Cursor

Com o banco rodando (`docker compose up -d postgres` e os documentos indexados):

**Claude Desktop — transporte stdio** (`claude_desktop_config.json`):

```json
{
  "mcpServers": {
    "atlas": {
      "command": "dotnet",
      "args": ["run", "--project", "/caminho/atlas-mcp/src/Atlas.Mcp", "--", "--stdio"],
      "env": {
        "ConnectionStrings__Postgres": "Host=localhost;Database=atlas;Username=atlas;Password=atlas"
      }
    }
  }
}
```

**Cursor / clientes HTTP — Streamable HTTP** (`.cursor/mcp.json`):

```json
{ "mcpServers": { "atlas": { "url": "http://localhost:8090/mcp" } } }
```

Depois é só perguntar no Claude: *"Segundo o runbook do time, o que faço se a API de pagamentos ficar lenta?"* — ele
chama `search_knowledge` no seu servidor.

**Testando com o MCP Inspector:** `npx @modelcontextprotocol/inspector` → conecte em `http://localhost:8090/mcp`
para ver as tools, os schemas gerados e chamar cada uma manualmente.

> Detalhe importante do modo stdio: o **stdout é o canal do protocolo**. Qualquer `Console.WriteLine` ou log no stdout
> corrompe o JSON-RPC. Por isso o `Program.cs` manda todos os logs para o **stderr**.

---

## 6. Decisões técnicas (ADRs)

### ADR-01 · Servidor MCP separado da API

* **Decisão:** a base de conhecimento é exposta por um serviço MCP próprio (`Atlas.Mcp`). A API **consome** esse
  servidor como qualquer cliente faria.
* **Por quê:** uma única implementação das tools atende o app, o Claude Desktop e o Cursor. A API não conhece as
  tools em tempo de compilação — descobre via `tools/list`. **Adicionar uma tool no servidor faz ela aparecer no
  agente sem alterar a API.**
* **Alternativa:** chamar o `KnowledgeStore` direto da API (mais simples, mas acopla e não reaproveita).
* **Custo:** um salto de rede a mais por tool call (~ms dentro do cluster).

### ADR-02 · SDK oficial `ModelContextProtocol` com versão fixa

* Tools declaradas com atributos (`[McpServerToolType]`, `[McpServerTool]`, `[Description]`). O SDK gera o **JSON
  Schema** a partir da assinatura do método. Serviços (`KnowledgeStore`) são **injetados como parâmetro** e não
  aparecem no schema.
* **Versão fixada** (`0.3.0-preview.4`): o SDK evolui rápido e mudou nomes de API entre previews. Fixar garante build
  reproduzível; atualizar é uma tarefa consciente.
* O cliente lê o resultado do `tools/call` **pelo JSON do protocolo** (`content[].text`) em vez de depender dos nomes
  de classes do SDK — mais resistente a mudanças.

### ADR-03 · Kafka para a ingestão

* **Contexto:** indexar envolve chamar o modelo de embedding para cada trecho — lento e sujeito a rate limit. O
  upload não pode esperar isso.
* **Decisão:** o upload grava o documento como `Queued`, publica `DocumentUploaded` no Kafka e responde **202
  Accepted**. Um worker consome e indexa.
* **Por que Kafka (e não RabbitMQ, como no Aegis):**
  * **Log retido e replay:** trocar o modelo de embedding? Basta resetar o offset do consumer group e reprocessar
    tudo. No RabbitMQ a mensagem some após o ack.
  * **Partições + chave:** ordem garantida por documento e paralelismo natural (3 partições → até 3 workers).
  * **Vários consumer groups:** amanhã outro serviço (ex.: auditoria, notificação) lê o mesmo tópico sem afetar a
    ingestão.
* **Custo:** retry/DLQ não vêm prontos como no RabbitMQ — implementei no consumer (seção 7).

### ADR-04 · Reconciliador em vez de Outbox

* **Contexto:** gravar no Postgres e publicar no Kafka é um *dual write*.
* **Decisão:** um `BackgroundService` republica documentos parados em `Queued` há mais de 30 s.
* **Por que não Outbox aqui:** o próprio registro já tem um status que significa "pendente". O reconciliador
  aproveita isso com muito menos código. No **Aegis** usei Transactional Outbox porque lá o evento não tem um
  "status pendente" natural e a latência importa mais. **Escolher o padrão pelo contexto** é a lição.
* **Seguro porque:** o consumer é idempotente — republicar o mesmo documento não duplica nada.

### ADR-05 · pgvector em vez de banco vetorial dedicado

* Documento, status e vetores no mesmo banco → **indexação transacional**: apagar trechos antigos, inserir os novos e
  marcar `Indexed` numa transação só.
* Filtros relacionais e busca vetorial na **mesma query** (`JOIN documents`).
* **HNSW + `vector_cosine_ops`**. Operador `<=>` = distância de cosseno; `1 - distância` = similaridade.
* **Quando trocaria:** dezenas de milhões de vetores, necessidade de busca híbrida avançada ou multi-tenant com
  isolamento forte → Qdrant/Weaviate/Pinecone. No Aegis usei **Redis** para comparar abordagens.

### ADR-06 · SQL explícito com Npgsql (sem ORM) + `COPY` binário

* As queries vetoriais são o coração do projeto — ficam visíveis, não escondidas num ORM.
* Inserção de trechos via **`COPY … FROM STDIN (FORMAT BINARY)`**, o caminho mais rápido do Postgres para muitas linhas.
* **Embeddings calculados antes de abrir a transação:** chamadas de rede não devem segurar locks no banco.

### ADR-07 · Agente com loop limitado e trace transparente

* Loop **ReAct simplificado** com no máximo 5 rodadas. Erros de tool voltam para o LLM como resultado (ele pode tentar
  outra abordagem) em vez de derrubar a requisição.
* **Todo passo vira evento** (`llm`, `tool_call`, `tool_result`, `answer`) e é mostrado na UI com tempo de cada etapa.
  Transparência gera confiança e facilita depurar respostas ruins.
* **Janela de contexto:** só as últimas 10 mensagens vão para o LLM (custo e limite de tokens).

### ADR-08 · Streaming por SSE sobre POST

* O chat precisa enviar um corpo (histórico) **e** receber um stream. `EventSource` só faz GET; então o frontend usa
  `fetch` + `ReadableStream` + `TextDecoderStream` e faz o parse do protocolo SSE (blocos separados por linha em branco).
* `X-Accel-Buffering: no` e `proxy_buffering off` no nginx para os eventos chegarem na hora.

### ADR-09 · Abstração de LLM compartilhada

Mesmo desenho do Aegis: `ILlmClient` com `OpenAiCompatibleClient` (OpenAI, Azure, Ollama, LM Studio) e
`FakeLlmClient` (determinístico, para demo e testes). A dimensão do embedding vem do provedor e define o schema do
banco.

---

## 7. Pipeline de ingestão com Kafka

```
POST /documents ─► INSERT documents (Queued) ─► produce(key=documentId) ─► 202 Accepted
                                                       │
        ┌──────────────────────────────────────────────┘
        ▼
  partição = hash(documentId) % 3  ──►  worker (consumer group "atlas-ingestion")
        │
        ├─ TryClaim: Queued/Failed → Indexing   (se já Indexed: ignora → idempotente)
        ├─ Chunker.Split(conteúdo)
        ├─ embeddings (fora da transação)
        ├─ BEGIN; DELETE chunks; COPY chunks; UPDATE status=Indexed; COMMIT
        └─ commit do offset  ← só depois de tudo dar certo
```

| Configuração | Valor | Por quê |
|---|---|---|
| `EnableAutoCommit` | `false` | Offset só avança depois de processar (at-least-once) |
| `AutoOffsetReset` | `Earliest` | Consumer group novo lê o tópico desde o início |
| Produtor `Acks` | `All` | Broker só confirma depois de replicar |
| Produtor `EnableIdempotence` | `true` | Retries do produtor não duplicam a mensagem na partição |
| Chave da mensagem | `documentId` | Ordem por documento + distribuição entre partições |
| Partições | 3 | Até 3 workers em paralelo (`replicas: 2` no compose) |
| Retry | 3× com backoff | Falhas transitórias (LLM, rede) |
| DLQ | `atlas.documents.uploaded.dlq` | **Poison pill** não trava a partição; documento fica `Failed` |

**Por que o consumer roda numa thread dedicada?** `Consume()` do Confluent.Kafka é bloqueante. Rodar com
`TaskCreationOptions.LongRunning` evita prender uma thread do thread pool.

**Rebalance:** ao subir ou derrubar um worker, o Kafka redistribui as partições do group. Como o offset só é
commitado depois do processamento, uma mensagem em andamento durante o rebalance é reprocessada pelo novo dono —
de novo, seguro graças à idempotência.

---

## 8. RAG: chunking, embeddings e busca vetorial

![Busca vetorial](docs/images/atlas-3.png)

**Chunking recursivo** (`Atlas.Core/Knowledge/Chunker.cs`), mesma ideia do `RecursiveCharacterTextSplitter`:

1. quebra por **títulos Markdown** (seção = unidade de sentido);
2. dentro da seção, agrupa **parágrafos** até ~800 caracteres;
3. parágrafo gigante → **janelas com sobreposição** de 120 caracteres.

Cada trecho leva o **título da seção** como prefixo, para não perder o contexto quando é recuperado sozinho.

**Por que trechos pequenos?** Embedding de um texto longo "dilui" o significado; trechos focados dão matches mais
precisos e prompts menores (mais baratos e com menos ruído para o LLM).

**A busca** (o SQL de verdade):

```sql
SELECT c.document_id, d.title, c.position, c.text, 1 - (c.embedding <=> $1) AS score
FROM chunks c JOIN documents d ON d.id = c.document_id
ORDER BY c.embedding <=> $1     -- usa o índice HNSW
LIMIT $2;
```

A aba **Busca vetorial** da UI é um playground desse SQL, sem LLM: mostra o score de cada trecho. É a primeira coisa
a olhar quando o agente responde algo estranho — **se o retrieval traz o trecho errado, nenhum prompt salva a resposta.**

---

## 9. O agente e o loop de tools

Arquivo: `src/Atlas.Api/Chat/ChatAgent.cs`

```
pergunta
   │
   ▼
tools/list (MCP) ──► converte JSON Schema → formato de function calling
   │
   ▼
┌─► LLM ──► quer tool? ──não──► resposta final (com citações) ──► fim
│              │ sim
│              ▼
│     tools/call (MCP) ──► resultado (ou erro) volta como mensagem role=tool
└──────────────┘          (no máximo 5 rodadas)
```

O **prompt de sistema** obriga a usar `search_knowledge` antes de responder, responder **só** com base no que as
tools retornarem, admitir quando não sabe e citar no formato `[titulo#n]` — que a UI transforma em selos clicáveis.

---

## 10. Frontend React

![Documentos](docs/images/atlas-2.png)

* **React 19 + Vite + TypeScript strict**, sem biblioteca de estado: `useState` e atualizações imutáveis bastam
  para este escopo.
* **Chat com trace ao vivo:** cada evento SSE atualiza **só a última mensagem** (`patchLast`) de forma imutável.
  Botão "Parar" usa `AbortController` para cancelar o stream (o cancelamento chega ao backend via `CancellationToken`).
* **Markdown mínimo e seguro:** escapa o HTML **antes** de aplicar negrito, código e citações → sem XSS mesmo
  usando `dangerouslySetInnerHTML`.
* **Documentos:** upload de `.md`/`.txt`, polling de 2 s para acompanhar `Queued → Indexing → Indexed`.
* **Modo demo** (`VITE_DEMO=true`): uma implementação da mesma interface `AtlasApi` em memória. O resto do app não
  sabe a diferença — o mesmo princípio de porta/adaptador do backend.

---

## 11. Estrutura de pastas

```
atlas-mcp/
├── src/
│   ├── Atlas.Core/                  # Compartilhado
│   │   ├── Knowledge/               # KnowledgeStore (pgvector, SQL), Chunker, modelos, tópicos
│   │   ├── Llm/                     # ILlmClient, OpenAiCompatibleClient, FakeLlmClient
│   │   └── ServiceCollectionExtensions.cs
│   ├── Atlas.Mcp/                   # SERVIDOR MCP
│   │   ├── Tools/KnowledgeTools.cs  # search_knowledge, list_documents, get_document
│   │   └── Program.cs               # HTTP (padrão) ou --stdio
│   ├── Atlas.Api/
│   │   ├── Chat/                    # ChatAgent, McpToolGateway (CLIENTE MCP), endpoint SSE
│   │   ├── Documents/               # Upload, busca, produtor Kafka, reconciliador, seed
│   │   └── Program.cs
│   └── Atlas.Ingestion.Worker/      # Consumer Kafka: chunk → embed → COPY → Indexed (retry + DLQ)
├── samples/                         # ADRs, runbook e guias fictícios (seed da base)
├── tests/Atlas.Core.Tests/          # xUnit: chunking e embeddings
├── web/                             # React 19 + Vite (+ modo demo) + nginx
├── docker-compose.yml               # pgvector, Kafka (KRaft), Kafka UI, MCP, API, worker x2, web
└── .github/workflows/ci.yml
```

---

## 12. API

| Método | Rota | Descrição |
|---|---|---|
| `POST` | `/api/documents` | `{title, content}` → **202 Accepted** (indexação assíncrona) |
| `GET` | `/api/documents` | Documentos com status e número de trechos |
| `GET` | `/api/search?q=&k=` | Busca vetorial direta (sem LLM) |
| `POST` | `/api/chat` | `{messages:[{role,content}]}` → `text/event-stream` com `tools`, `llm`, `tool_call`, `tool_result`, `answer`, `done` |
| `POST/GET` | `:8090/mcp` | Endpoint MCP (Streamable HTTP) |

---

## 13. Testes

```bash
dotnet test
```

* **Chunker:** quebra por seções mantendo o título; janelas respeitam o tamanho máximo; parágrafos pequenos são agrupados.
* **Embeddings do Fake:** determinísticos, normalizados (norma 1) e textos parecidos ficam mais próximos que textos
  diferentes — a propriedade de que o RAG depende.

---

## 14. Limitações e próximos passos

- [ ] **Busca híbrida:** combinar vetor + full-text (`tsvector`) com *Reciprocal Rank Fusion* — melhora muito
      termos exatos como nomes de alertas e feature flags.
- [ ] **Re-ranking** dos top-20 com um cross-encoder antes de enviar os top-4 ao LLM.
- [ ] **Streaming token a token** da resposta final (hoje o stream é de eventos do agente; a resposta chega inteira).
- [ ] **Autenticação no servidor MCP** (OAuth 2.1, como a especificação MCP recomenda para servidores remotos) e
      controle de acesso por documento.
- [ ] **Avaliação de RAG** (ex.: perguntas de referência medindo *recall@k* e fidelidade da resposta).
- [ ] **Schema Registry** (Avro/Protobuf) para versionar o contrato das mensagens Kafka.
- [ ] **Observabilidade:** OpenTelemetry ponta a ponta (HTTP → Kafka → worker → MCP → LLM) e custo por pergunta.
- [ ] Atualizar o SDK MCP para a versão estável mais recente.

---

## 15. Perguntas de entrevista (com respostas)

<details>
<summary><b>Qual a diferença entre MCP e function calling?</b></summary>

Function calling é o **mecanismo do LLM**: ele devolve "quero chamar a função X com estes argumentos". MCP é o
**protocolo de integração**: padroniza como um app descobre e executa essas funções num servidor externo. No Atlas os
dois trabalham juntos — o agente pega as tools via MCP, oferece ao LLM via function calling e, quando o LLM pede,
executa via MCP.
</details>

<details>
<summary><b>Por que o servidor MCP não chama o LLM?</b></summary>

Porque a responsabilidade dele é expor capacidades (buscar, ler documentos), não raciocinar. Quem decide o que fazer
é o cliente (Claude, Cursor, nosso agente). Isso mantém o servidor simples, barato e reaproveitável por qualquer modelo.
</details>

<details>
<summary><b>O que acontece se o worker cair no meio da indexação?</b></summary>

O offset não foi commitado, então outra réplica (ou a mesma, ao voltar) relê a mensagem. O documento está em
`Indexing`; `TryClaim` aceita esse estado, apaga os trechos parciais e regrava tudo numa transação. Nada fica
duplicado nem pela metade.
</details>

<details>
<summary><b>Por que não usar auto-commit no Kafka?</b></summary>

Com auto-commit, o offset pode avançar **antes** do processamento terminar. Se o worker cair, a mensagem é perdida
(at-most-once). Com commit manual depois do processamento temos at-least-once, e a idempotência do consumer cuida
das duplicatas.
</details>

<details>
<summary><b>Como você escolheria o tamanho do chunk?</b></summary>

Empiricamente, com avaliação: perguntas de referência, medindo se o trecho certo aparece no top-k. Pontos de partida
comuns ficam entre 500 e 1000 caracteres com 10–20% de sobreposição. Trecho grande dilui o embedding; trecho pequeno
perde contexto. Respeitar a estrutura do documento (seções) costuma ganhar de cortes cegos.
</details>

<details>
<summary><b>Por que HNSW e não IVFFlat no pgvector?</b></summary>

HNSW tem melhor relação velocidade/recall e não precisa de "treino" com os dados antes de criar o índice (IVFFlat
precisa de dados para calcular as listas). O custo é mais memória e build do índice mais lento — aceitável para uma
base de documentação.
</details>

<details>
<summary><b>Como evitar que o assistente invente respostas?</b></summary>

Prompt que obriga a responder só com base nos resultados das tools e admitir quando não sabe; citações obrigatórias
para o usuário conferir; o playground de busca para verificar o retrieval; e, como próximo passo, avaliação
automática de fidelidade (a resposta é suportada pelos trechos?).
</details>

<details>
<summary><b>Kafka ou RabbitMQ?</b></summary>

Depende do padrão. **Kafka** quando você quer um log durável com replay, vários consumidores independentes e ordem
por chave (ingestão, eventos de domínio). **RabbitMQ** quando você quer filas de trabalho com roteamento flexível,
retry/DLQ por mensagem e baixa latência (comandos, tarefas). Uso os dois nos meus projetos justamente por isso:
Kafka no Atlas, RabbitMQ no Aegis.
</details>

---

## 16. Atlas × Aegis: comparação de escolhas

Os dois projetos foram desenhados para resolver problemas parecidos com ferramentas diferentes — e para mostrar
**por que** cada uma foi escolhida em cada contexto.

| Tema | [Aegis](https://github.com/Samyrtenorio/aegis-payments) | Atlas |
|---|---|---|
| Mensageria | RabbitMQ + MassTransit (work queue, retry, DLQ prontos) | Kafka (log, partições, replay) |
| Dual write | Transactional Outbox | Reconciliador por status |
| Banco vetorial | Redis 8 (HNSW) | PostgreSQL + pgvector (HNSW) |
| Acesso a dados | EF Core | Npgsql + SQL explícito + COPY |
| IA | Agente de decisão com guardrails | Agente de Q&A com tools via MCP |
| Integração de tools | Tools internas (in-process) | Tools remotas via **MCP** |
| Tempo real | SSE via GET (`EventSource`) | SSE via POST (`fetch` + stream) |
| Frontend | Angular 20 (zoneless, Signals) | React 19 + Vite |

---

<div align="center">

Feito por **Samyr Akin Cavalcanti** ·
[LinkedIn](https://www.linkedin.com/in/samyrakin-dotnet/) ·
[GitHub](https://github.com/Samyrtenorio) ·
[Portfólio](https://samyr-portfolio.vercel.app)

</div>
