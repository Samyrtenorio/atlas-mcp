# ADR-002: pgvector como banco vetorial da base de conhecimento

Status: Aceito · Data: 2026-05-18 · Exemplo fictício para o Atlas

## Contexto
Precisamos de busca semântica sobre ADRs, runbooks e guias internos para um assistente de engenharia. O volume previsto é de até 2 milhões de trechos. Já operamos PostgreSQL gerenciado com backup, réplicas e monitoramento.

## Decisão
Usar a extensão pgvector no PostgreSQL existente, com índice HNSW e distância de cosseno. Documentos, status de indexação e vetores ficam no mesmo banco.

## Alternativas consideradas
Pinecone e Qdrant oferecem recursos avançados de filtragem e escala horizontal, mas adicionam um fornecedor ou um cluster novo para operar. Redis com busca vetorial tem latência menor, mas a persistência dos dados exigiria cuidados extras.

## Consequências
Transações únicas entre documento e trechos, filtros relacionais na mesma consulta e nenhuma infraestrutura nova. Se passarmos de 10 milhões de vetores ou a latência p99 da busca passar de 150 ms, reavaliamos um banco vetorial dedicado.
