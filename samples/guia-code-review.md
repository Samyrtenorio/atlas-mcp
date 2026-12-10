# Guia de code review do time

Exemplo fictício para o Atlas.

## Objetivo
O code review existe para compartilhar conhecimento e encontrar problemas cedo, não para provar quem está certo. Todo pull request precisa de pelo menos uma aprovação de alguém que não escreveu o código.

## Tamanho do pull request
Pull requests devem ter no máximo 400 linhas alteradas. Mudanças maiores devem ser divididas em partes que possam ser revisadas e implantadas separadamente, usando feature flags quando necessário.

## O que olhar primeiro
Primeiro a correção e a segurança: validação de entrada, autorização, tratamento de erros e idempotência em operações financeiras. Depois os testes: o comportamento novo está coberto? Por último legibilidade e padrões. Comentários de estilo que o linter poderia pegar devem virar regra do linter.

## Prazo
Revisões devem ser feitas em até um dia útil. Se o revisor não puder, ele avisa e indica outra pessoa.
