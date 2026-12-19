# Jus Sync 1.2.0 · Validação

## Entrega

O instalador inclui o aplicativo x64 e o runtime .NET 8. Feche a versão anterior antes de instalar. Os arquivos de configuração e os perfis existentes são reaproveitados. No Android, o Jus Sync Remoto 1.1.0 carrega do notebook o painel da versão atual. O instalador está sem assinatura Authenticode.

## Ajuste de atraso

Selecione 25 ms no cartão da saída para aproximar os cliques. Refine em 5 ms, 1 ms ou 0,25 ms. O campo **Valor em ms** aceita de 0 a 2.000 ms com até duas casas decimais. Digite, por exemplo, **275,25** e use **Aplicar**. O passo e o valor podem ser ajustados enquanto o áudio toca.

## Verificações executadas

| Área | Resultado |
| --- | --- |
| Windows x64 | Publicação WPF e projeto de testes Windows compilados para .NET 8 sem erros ou avisos. |
| Controles | 18 bindings XAML auditados. O modelo do cartão confirmou a atualização do medidor e a edição com vírgula. |
| Persistência | Leitura de perfis com milissegundos inteiros e gravação, reabertura e recuperação do backup com valores decimais. |
| Motor | Um ajuste de 251,25 ms deslocou o impulso em 12.060 amostras a 48 kHz. O ajuste de 0,01 ms produziu um deslocamento de 0,48 amostra e alterou o sinal interpolado. Verificadas também a transição durante a reprodução e a compensação de deriva em sinal sintético. |
| Controle móvel | Página real servida pelo Kestrel, testada em Chromium a 360 px com saídas simuladas. Pareamento, passos de 25 e 0,25 ms, valor digitado com vírgula, validação de faixa, mudo, volume, prioridade e calibração. Teste executado por WebSocket e por HTTP. |

A janela WPF em execução, o APK no Galaxy e o alinhamento acústico entre a TV e a Alexa precisam de teste em aparelhos físicos. O roteiro está em `TESTES_REAIS.md`. Os testes sintéticos validam a resolução configurável e a atuação no sinal digital. O Bluetooth e o processamento da TV podem variar o atraso audível.
