# Runbook: latência alta na API de pagamentos

Exemplo fictício para o Atlas.

## Sintomas
O alerta PaymentsApiLatencyHigh dispara quando a latência p95 passa de 800 ms por 5 minutos. Clientes relatam timeout ao confirmar transferências.

## Diagnóstico
Primeiro verifique o dashboard de conexões do PostgreSQL: pool esgotado é a causa mais comum. Depois verifique o lag do consumer group de liquidação no Kafka. Por último verifique a latência do provedor de câmbio, que é chamado de forma síncrona na cotação.

## Mitigação
Se o pool estiver esgotado, aumente temporariamente o tamanho do pool para 80 e reinicie as réplicas uma de cada vez. Se o provedor de câmbio estiver lento, ative a feature flag fx-cache-fallback, que usa a última cotação válida por até 10 minutos. Nunca desative a validação de idempotência para ganhar desempenho: isso pode duplicar transferências.

## Pós-incidente
Abra um postmortem em até 48 horas, sem busca de culpados, com linha do tempo, causa raiz e ações preventivas com responsável e prazo.
