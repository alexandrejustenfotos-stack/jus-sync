# Histórico de versões

## Jus Sync 1.2.0

- Refinamento visual dos cartões de saída, controles de reprodução, medidores e painel do celular.
- Passos de 0,1, 0,25, 0,5, 1, 5, 10, 25, 50 e 100 ms por saída. O campo exato aceita vírgula ou ponto e até duas casas decimais.
- Atrasos fracionários preservados na comunicação local, nos perfis e na leitura das amostras.
- O Jus Sync Remoto 1.1.0 carrega o painel atualizado ao conectar ao computador.


## Jus Sync 1.1.0

- Novo Jus Sync Remoto para Android com leitura do QR, PIN no próprio aplicativo e diagnóstico de conexão.
- QR ampliado no Windows. O convite vale por cinco minutos. O painel do navegador conserva o QR até concluir o pareamento.
- Mudo independente para TV, Alexa e demais saídas, com confirmação do estado recebido do notebook.
- Controle remoto de início, parada, prioridade, origem, seleção de dupla e adição ou remoção de saídas. **Tocar juntas** volta a incluir as saídas que a prioridade anterior deixou em espera.
- Atualização dos dispositivos do Windows, cliques de teste, calibração e perfis acessíveis pelo celular.
- Rota HTTP autenticada para manter o controle quando o WebSocket estiver indisponível.
- Atualização do Windows no mesmo local, preservando a configuração e os perfis. O APK instala como **Jus Sync Remoto** com identificador próprio.

## Jus Sync 1.0.1

- Corrige o encerramento ao criar o primeiro cartão de saída com **+ Adicionar** ou **Selecionar dupla**. O medidor recebe a leitura de Level em OneWay. A atualização por PropertyChanged continua ativa.
- Explicita o sentido dos bindings de exibição. Os sliders de atraso e volume continuam editáveis.
- Valida a origem e as saídas ativas. A seleção HDMI + Bluetooth é enviada ao motor como uma única alteração, com reaproveitamento dos ajustes da combinação.
- Melhora a recuperação após mudanças de dispositivos. Uma saída desconectada mantém seu ajuste. A reabertura é tentada quando o endpoint reaparece no Windows.
- Registra versão, alterações de dispositivos e detalhes de exceções no diagnóstico local.
- Reforça a recuperação da saída padrão anterior do Windows, inclusive em falhas de monitoramento ou encerramento. Uma restauração incompleta conserva o registro de recuperação e respeita mudanças manuais de saída.
- Mantém o controle remoto e o APK Android 1.0 compatíveis. A configuração e os perfis locais são preservados na atualização.

O instalador inclui o .NET e usa a configuração nativa de firewall do Windows. O cabo virtual, quando usado como origem, é instalado separadamente pelo fabricante.
