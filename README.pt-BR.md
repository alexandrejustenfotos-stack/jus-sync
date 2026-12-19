# JUS SYNC 1.2.0

**Um áudio. Várias caixas. Tudo sincronizado.**

Jus Sync distribui o mesmo áudio do Windows para saídas independentes. O caso principal é a TV por HDMI e a Alexa por Bluetooth, ambas conectadas ao notebook. Use o Jus Sync Remoto no Android para comandar a reprodução, a seleção de saídas, o mudo, o volume e a sincronia pela rede local.

## Instalação

1. Feche o Jus Sync e execute `JusSync_V1.2.0_Setup_x64.exe` no Windows 10 ou 11 de 64 bits. Você pode instalar sobre a versão anterior e manter as configurações. O instalador inclui o .NET e está sem assinatura digital.
2. Mantenha o componente **Firewall** selecionado se for usar o celular. A regra permite conexões ao executável instalado pela sub-rede do Wi-Fi com perfil **Privado**.
3. Para capturar o áudio do Windows no modo recomendado, instale separadamente um cabo virtual compatível, como o VB-CABLE para Windows. O Jus Sync mostra o atalho do fabricante quando a entrada está ausente. Reinicie o Windows se o instalador do driver pedir. [Download no site do VB-Audio](https://vb-audio.com/Cable/)
4. Conecte a TV ao notebook por HDMI. Coloque a Alexa em modo de pareamento dizendo “Alexa, parear Bluetooth”. No **Bluetooth do notebook**, escolha o Echo. Se o Windows mostrar uma saída estéreo e outra de chamadas, use a estéreo. [Perfis Bluetooth no Windows](https://learn.microsoft.com/pt-br/windows-hardware/drivers/bluetooth/bluetooth-classic-audio)

A primeira instalação do driver requer o arquivo do fabricante. A reprodução e o controle do celular funcionam na rede local mesmo com a internet desconectada.

## Coloque as duas caixas para tocar

1. Abra o **Jus Sync**. Em **Entrada de áudio**, escolha **Jus Sync Virtual Audio** e selecione **CABLE Input (VB-Audio Virtual Cable)** no campo ao lado. CABLE Input é o dispositivo de reprodução que recebe o áudio do Windows.
2. Clique em **Selecionar dupla**. Confira os nomes da TV e da Alexa. Use **+ Adicionar** para escolher saídas específicas ou incluir um dispositivo USB.
3. Clique em **Iniciar áudio**. Com a troca automática marcada, o Jus Sync seleciona o cabo virtual como saída padrão depois que a captura e pelo menos uma saída ficam prontas. Abra o YouTube, Spotify ou outro aplicativo e dê play.
4. Se um aplicativo continuar tocando na saída anterior, abra **Configurações de som → Mixer de volume**, selecione a saída padrão para o aplicativo ou reabra o aplicativo. Se a troca automática falhar, escolha **CABLE Input** manualmente como saída padrão.
5. Clique em **Parar** para encerrar a distribuição. **Restaurar áudio do Windows** também serve para uma rota virtual selecionada manualmente. Se necessário, abra as configurações de som e escolha os alto-falantes do notebook ou a TV.

**Teste antes de instalar o cabo virtual.** Selecione as duas saídas e clique em **Teste de clique**. O teste gera o sinal dentro do Jus Sync e usa os mesmos fluxos WASAPI independentes de reprodução.

## Acerte a sincronia

- **Selecionar dupla** sugere **+250 ms** no HDMI quando a TV entra pela primeira vez. Use esse número como ponto de partida.
- Em **Calibrar sincronia**, ouça do lugar em que vai ficar. Se ouvir dois cliques, atrase a saída que toca primeiro. Experimente passos de 25 ms e, à medida que os cliques se aproximarem, reduza para 5, 1 ou 0,25 ms.
- No cartão de cada saída, escolha o **Passo do ajuste** e use **−** ou **+**. Estão disponíveis 0,1, 0,25, 0,5, 1, 5, 10, 25, 50 e 100 ms.
- Digite um valor como **275,25** em **Valor em ms** e clique em **Aplicar**. Cada saída aceita de 0 a 2.000 ms com até duas casas decimais. A troca de atraso usa uma transição curta durante a reprodução. Volume e mudo são independentes.
- A precisão configurável é de 0,01 ms. O alinhamento acústico depende também da latência da caixa, do processamento da TV e do lugar de escuta.
- **Encerrar e salvar** salva o ajuste para a combinação atual e cria um perfil de calibração. **Salvar perfil** permite dar nomes como *Filmes* ou *Festa*.
- Em **Teste audiovisual**, arraste a janela até a TV e maximize. Compare o pulso visual com a palma, a batida e a contagem falada.

Para filmes, **Sincronia entre as saídas** usa os atrasos salvos. **Imagem da TV** usa apenas HDMI e aplica zero atraso do perfil. **Priorizar caixa Bluetooth** usa só a caixa. **Menor atraso** escolhe uma saída e reduz o buffer quando o driver permite. A latência física da TV e do Bluetooth continua somada à do software.

A distância entre a TV e a Alexa pode alterar o alinhamento audível de um lugar para outro. O Jus Sync copia o programa estéreo inteiro para cada dispositivo. Dividir esquerda e direita por duas caixas físicas requer um par estéreo compatível.

## Use o celular

1. Use o APK **Jus Sync Remoto 1.1.0** no Android. O painel atualizado é carregado pelo aplicativo a partir do Jus Sync 1.2.0 do notebook. Abra o arquivo em **Meus Arquivos → Downloads**. Se o download vier em ZIP, extraia antes de abrir o APK. O aplicativo usa um identificador novo e pode conviver com o antigo Jus Sync Controle.
2. Conecte notebook e celular ao mesmo Wi-Fi. No Windows, em **Configurações → Rede e Internet → Wi-Fi → Propriedades da rede**, escolha o perfil **Privado**. Use a rede principal da casa, com comunicação entre os aparelhos.
3. No Jus Sync do notebook, clique em **Conectar celular**. Abra **Jus Sync Remoto** no Android, toque em **Ler QR do notebook** e confirme o PIN de seis dígitos exibido no Windows. Também é possível abrir o link completo no navegador do celular.
4. Na página, escolha **Tocar juntas** para ouvir a TV e a Alexa. Toque em **Mutar** no cartão da saída desejada e em **Ativar som** para restaurá-la. O volume e o atraso de cada saída são independentes.
5. Em **Gerenciar saídas**, selecione a dupla HDMI + Bluetooth ou adicione as saídas detectadas pelo Windows. Use **Atualizar dispositivos** para buscar mudanças e tentar reabrir as saídas selecionadas. A conexão Bluetooth da Alexa é feita no notebook.
6. Pelo celular, você pode iniciar e parar, escolher a origem com o áudio parado, calibrar com o clique e salvar ou carregar perfis.
7. Use **Novo QR** para parear outro aparelho, **Revogar celular** para retirar uma sessão ou **Desativar acesso remoto** para fechar o servidor.

Cada convite dura cinco minutos e funciona uma vez. O pareamento dura até duas horas. O controle usa WebSocket na rede local com consulta HTTP autenticada como alternativa se o WebSocket ficar indisponível. A sessão usa token e PIN. O transporte local é HTTP. Use uma rede Wi-Fi privada de confiança.

Se o telefone ficar sem resposta, confira o perfil **Privado** e a opção **Permitir controle no Wi-Fi privado (Firewall)** do instalador. A regra do Jus Sync limita o acesso à sub-rede local na interface sem fio, em TCP de 48291 a 48322. Se o PIN ou QR tiver vencido, clique em **Novo QR** no notebook.

## WASAPI Loopback avançado

Escolha uma **origem de reprodução diferente de todas as saídas**. Toque áudio nessa origem e inicie o Jus Sync. Um terceiro dispositivo de reprodução ou cabo virtual funciona como fonte. Em uma origem física, o próprio Windows também pode tocar nela. As preferências de volume e atraso do Jus Sync afetam as cópias que ele distribui. Alguns conteúdos protegidos ou fluxos em modo exclusivo podem ficar fora da captura compartilhada. [Gravação de loopback no Windows](https://learn.microsoft.com/pt-br/windows/win32/coreaudio/loopback-recording)

## Reconexão, perfis e suporte

- Se o Windows reativar o mesmo dispositivo Bluetooth ou HDMI, o Jus Sync reabre a saída. **Reconectar Alexa / Bluetooth** tenta reabrir o fluxo ou leva à tela de Bluetooth quando o endpoint está ausente.
- Se o áudio Bluetooth ficar abafado, encerre aplicativos que ativaram o microfone do headset ou selecione o microfone interno do notebook. O Windows 11 pode alternar o modo da mesma saída automaticamente.
- **Copiar diagnóstico** inclui relógios, formato, faltas de áudio e eventos recentes. **Exportar configurações** grava um JSON. Para restaurar um backup, feche o Jus Sync e copie seu JSON para `%LOCALAPPDATA%\JusSync\config.json`.
- A opção de inicialização abre o Jus Sync minimizado ao entrar no Windows. A reprodução continua dependendo de **Iniciar áudio**.
- O menu Iniciar inclui um atalho **Restaurar áudio do Windows** que lê o registro de recuperação do Jus Sync. Ele também está acessível executando `JusSync.exe --restore`. Se o cabo virtual tiver sido definido manualmente, use o botão de restauração dentro da janela ou selecione uma saída física nas configurações do Windows.

## Código e compilação

Requer SDK .NET 8. Para compilar no Windows, use `dotnet build JusSync.sln -c Release`. Para rodar as verificações do motor e do servidor, use `dotnet run --project tests/JusSync.Checks -c Release`. Para gerar o instalador, instale NSIS 3.x e execute `installer\Build-Installer.ps1` no PowerShell. A compilação restaura as dependências do NuGet.

O pacote inclui a [arquitetura](docs/ARQUITETURA.md) e o [plano de testes com hardware](docs/TESTES_REAIS.md). Se estiver lendo a partir da pasta instalada, consulte `ARQUITETURA.md` e `TESTES_REAIS.md` ao lado deste guia.
