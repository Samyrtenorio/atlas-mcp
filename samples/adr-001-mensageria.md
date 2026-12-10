# ADR-001: Kafka para eventos de domínio e RabbitMQ para comandos

Status: Aceito · Data: 2026-03-02 · Exemplo fictício para o Atlas

## Contexto
Os serviços de pagamentos publicam eventos que vários times consomem (antifraude, contabilidade, notificações). Alguns consumidores precisam reprocessar o histórico dos últimos 7 dias após um bug. Ao mesmo tempo, temos tarefas pontuais (gerar comprovante, enviar e-mail) que precisam de retry por mensagem e roteamento simples.

## Decisão
Eventos de domínio (PaymentCreated, PaymentSettled) vão para o Kafka, com retenção de 7 dias e chave igual ao id do pagamento para garantir ordem por pagamento. Comandos e tarefas assíncronas vão para o RabbitMQ, com fila por consumidor, retry exponencial e dead-letter queue.

## Consequências
O Kafka permite replay e vários consumer groups independentes lendo o mesmo tópico. O RabbitMQ simplifica o tratamento de falhas por mensagem. O custo é operar duas plataformas; o time de plataforma assume a operação de ambas. Todo consumidor deve ser idempotente, porque as duas plataformas entregam pelo menos uma vez.
