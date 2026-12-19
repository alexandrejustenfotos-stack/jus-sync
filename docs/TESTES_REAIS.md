# Plano de testes com TV HDMI e Alexa Bluetooth

## Bancada

Use um notebook x64 com Windows 10 ou 11, TV com HDMI, Echo Dot ou outra caixa Bluetooth A2DP, celular Android e Wi-Fi privado. Comece com os dois aparelhos conectados diretamente ao notebook. Anote a versão do Windows, o modelo e o modo de som da TV, o modelo da caixa e a posição em que você está ouvindo.

Se tiver um segundo celular ou gravador, grave o clique com a captação no lugar de escuta. Para uma medição mais precisa, coloque dois microfones em canais separados, um muito próximo da TV e outro muito próximo da caixa, e compare os picos na mesma trilha. Faça primeiro uma gravação de cada saída isolada para identificar qual pico é de qual caixa. Use 1 a 2 ms como objetivo de ajuste se o ambiente, a captação e o equipamento permitirem. A distância entre fontes muda o atraso medido.

| Cenário | Procedimento | Resultado esperado |
| --- | --- | --- |
| Instalação offline | Instale o driver virtual e depois rode o instalador do Jus Sync com a internet desligada. Abra pelo menu Iniciar. | O app inicia pela publicação x64 e abre sem buscar dependências. |
| Regressão ao adicionar saídas | Com HDMI, Alexa A2DP e VB-CABLE reconhecidos, adicione a TV sozinha, remova e adicione a Alexa sozinha. Depois clique em **Selecionar dupla**. | Cada cartão abre com nível, volume e atraso. A janela permanece aberta. |
| Som nos dois aparelhos | Escolha **Jus Sync Virtual Audio** com **CABLE Input**, selecione TV e Echo e toque música pelo navegador. Depois teste Spotify e um player de vídeo. | As duas saídas reproduzem o mesmo conteúdo. O nível aparece nos dois cartões. |
| Volume independente | Mude a TV de 80% para 40% e mude o mudo da Alexa pelo celular. | Apenas a saída visada muda. O estado aparece na tela do notebook. |
| Atraso inteiro e fracionário | Some 25 ms, depois 0,25 ms só à TV. Digite 275,12 ms no campo exato e aplique. Salve e reabra o perfil. | Desktop e celular mostram os mesmos valores com vírgula. O ajuste reaparece no perfil e o player continua reproduzindo. |
| Calibração de clique | Use **Calibrar sincronia**. Mute alternadamente os aparelhos para identificar o primeiro clique. Aumente o atraso da saída rápida e finalize. | O clique fica audivelmente unido no lugar escolhido. Ao reabrir o app, o ajuste da combinação é recuperado. |
| Estabilidade | Reproduza por 30 minutos. Meça as diferenças no começo, após dez minutos e no fim. Observe **Copiar diagnóstico**. | O alinhamento se mantém próximo do ajuste inicial enquanto a latência física permanecer estável. Anote faltas no buffer e qualquer rebufferização Bluetooth. |
| Silêncio prolongado | Pause as fontes por 90 segundos. Retome e toque um clique. | O app mantém a rota enquanto as saídas estão ativas e volta a tocar. |
| Adição e remoção em reprodução | Toque música nas duas saídas. Remova a Alexa no Jus Sync e adicione-a novamente. Repita com a TV. | A saída mantida continua tocando. A outra retoma o áudio ao ser adicionada. A combinação salva recupera seu ajuste. |
| Bluetooth e HDMI | Desligue a caixa, remova o HDMI e volte a conectar separadamente. Repita com as duas ausentes. | A outra saída continua quando disponível. O celular exibe desconexão. Quando nenhuma saída estiver disponível, a rota automática é devolvida ao Windows até voltar uma saída selecionada. |
| A2DP e microfone | Se o acessório tiver microfone de chamadas exposto pelo Windows, abra uma chamada e escolha o microfone Bluetooth. Troque para o microfone interno novamente. | O app indica o microfone Bluetooth quando a sessão fica visível ao Core Audio. A qualidade depende da troca de perfil pelo Windows. |
| Teste audiovisual | Leve a janela de teste à TV e compare batida, palma e fala em cada prioridade. | O pulso e a contagem acompanham o estímulo gerado. Priorizar HDMI elimina o atraso configurado da TV, e a latência física permanece. |
| PIN e fim de sessão | Abra o Jus Sync Remoto, leia o QR ampliado e tente um PIN incorreto. Digite o PIN correto. Revogue no desktop. Gere um novo convite e deixe vencer. | PIN inválido e convite vencido são rejeitados. A conexão revogada perde acesso. |
| Retomada do controle | Feche o Jus Sync Remoto e use **Reabrir último controle**. Repita após revogar a sessão. | A sessão válida reabre. A revogada pede novo QR. |
| Rede e Firewall | Use Android no mesmo Wi-Fi sem internet. Depois mude o notebook de Wi-Fi ou altere o perfil para Público. | Comandos funcionam no Wi-Fi Privado. O servidor se desativa após mudança de rede ou perfil. |
| Loopback avançado | Use uma terceira saída como fonte. Tente depois selecionar a própria TV como origem e saída na mesma configuração. | O modo avançado reproduz a partir da origem válida e bloqueia a rota que realimentaria a captura. |
| Privilégios e retorno | Inicie com a troca automática. Pare pelo celular, feche normalmente e repita encerrando o processo principal pelo Gerenciador de Tarefas. | A saída padrão anterior volta se estiver disponível. Em caso de falha, confira o atalho **Restaurar áudio do Windows**. |
| Desinstalação | Feche o Jus Sync e desinstale pelo Windows. Confira o menu Iniciar e o Firewall. | Executáveis, atalhos e regra são removidos. Os perfis permanecem na pasta local para reinstalação. |

## Registro de execução

| Dado | Valor |
| --- | --- |
| Windows e build | |
| TV, modo de imagem/áudio e conexão | |
| Caixa Bluetooth | |
| Posição de escuta | |
| Delay da TV e da caixa | |
| Diferença residual no início, aos 10 min e aos 30 min | |
| Quedas, faltas e mensagens do diagnóstico | |

O teste automatizado do projeto valida o motor sintético e o servidor local. Execute este roteiro no Windows para verificar a instalação, a rota de sistema, a latência física e a reconexão com os seus dispositivos.
