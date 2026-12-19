# Arquitetura técnica do Jus Sync

## Componentes

| Projeto ou pasta | Responsabilidade |
| --- | --- |
| `src/JusSync.Core` | Modelos, perfis em JSON, buffers circulares, estimativa de drift e resampling. |
| `src/JusSync.Windows/Audio` | Loopback WASAPI, captura de tempo e PCM, saídas WASAPI compartilhadas, supervisão de dispositivos e testes de áudio. |
| `src/JusSync.Windows/Platform` | Core Audio, inventário de endpoints, rota padrão, guardião, diagnóstico e verificação do perfil de Wi-Fi. |
| `src/JusSync.Windows` | Aplicativo WPF, cartões e medidores, calibração audiovisual e configuração do controle remoto. |
| `src/JusSync.Remote` | Kestrel, pareamento, sessões, APIs WebSocket e HTTP autenticadas e página mobile incorporada. |
| `android` | Aplicativo Android com leitura ZXing, confirmação nativa do PIN e painel local em WebView. |
| `tests/JusSync.Checks` | Verificações do servidor real em loopback, buffers, atraso, formato simulado, relógios e persistência. |
| `installer` | Pacote NSIS, script de publicação e configuração do Firewall. |

## Rota de áudio

```mermaid
flowchart TD
    win["Aplicativos do Windows"] --> source["Cabo virtual ou terceira saída"]
    source --> grab["Captura WASAPI em loopback"]
    grab --> ring["Um buffer circular por saída"]
    ring --> hdmi["WASAPI HDMI"]
    ring --> bt["WASAPI Bluetooth"]
    ring --> more["WASAPI USB ou outra saída"]
```

O cabo virtual recomendado é um driver de terceiros instalado no Windows. A aplicação chama a rota de **Jus Sync Virtual Audio** e usa o endpoint de reprodução que o driver registra. A captura WASAPI dos dois modos roda em compartilhado com um cliente silencioso na origem. Quando o driver deixa de fornecer pacotes por silêncio, a captura mantém a linha do tempo com quadros silenciosos. Quando os pacotes retornam, o motor evita duplicar o intervalo preenchido. Uma rota cuja origem coincide com uma saída selecionada é bloqueada. [Gravação de loopback e restrições](https://learn.microsoft.com/pt-br/windows/win32/coreaudio/loopback-recording)

O motor lê o formato nativo da origem, interpreta PCM inteiro ou float e produz pares estéreo em float. Sinais multicanais recebem uma redução para estéreo com ganho conservador. As saídas convertem para seus próprios formatos compartilhados e cadências. Uma saída multicanal recebe os canais frontais, e uma saída mono recebe a média do par. Captura e renderizadores ficam em threads separadas. O aplicativo registra as threads de áudio no MMCSS quando disponível.

### Delays e relógios

- Cada saída tem um buffer circular de quatro segundos arredondado para potência de dois. A captura escreve os mesmos quadros de origem em todas as saídas selecionadas. Cada saída lê o próprio cursor.
- O instante de referência usa QPC dos pacotes WASAPI. O motor considera a fila de renderização de cada endpoint e aplica uma reserva de buffer. A calibração audível compensa o restante do caminho físico, como DSP da TV, transmissão Bluetooth e propagação no ambiente.
- O atraso solicitado é guardado como decimal de 0 a 2.000 ms com resolução de 0,01 ms. O motor converte esse valor em uma posição fracionária no buffer e interpola as amostras. Mudanças cruzam dois pontos de leitura ao longo de aproximadamente 35 ms. Ganho e mudo usam rampas curtas.
- O conversor calcula uma interpolação por filtro sinc janelado Blackman de 32 coeficientes e 256 fases. Em taxas de saída menores, o corte também diminui.
- O motor estima o desvio do clock de renderização por `IAudioClock` e QPC. A realimentação da posição de leitura corrige a diferença residual da fonte dentro de um limite para evitar variações bruscas de velocidade.
- Em descontinuidades, o motor reancora a leitura com transição. Mantém saída silenciosa enquanto aguarda dados, suaviza cortes por falta de quadros e exibe faltas de áudio no diagnóstico. O atraso acústico da caixa pode variar por modelo, codec, ambiente e reconexão. [IAudioClient e latência em compartilhado](https://learn.microsoft.com/pt-br/windows/win32/api/audioclient/nf-audioclient-iaudioclient-initialize)

### Estado e restauração

O supervisor recebe notificações do Core Audio e repete a enumeração para recuperar mudanças. Recria clientes WASAPI quando uma saída volta. Nomes amigáveis e ID do contêiner ajudam a sugerir a substituição de endpoints renomeados ou recriados. A disponibilidade física do Bluetooth é controlada pelo Windows. [Roteamento WASAPI e notificações](https://learn.microsoft.com/en-us/windows/win32/coreaudio/stream-routing)

Quando a troca automática está ativa, o app grava a rota anterior de cada papel do Windows antes de mudar a saída padrão. Um processo auxiliar monitora o processo principal e recebe um sinal quando o supervisor e a interface respondem. Ele tenta restaurar a rota após encerramento inesperado ou cerca de 18 segundos sem resposta. Nas saídas que o Windows ou o usuário já mudou, respeita o padrão atual. Quando a rota original some, procura uma saída física. Em caso de desligamento do sistema, uma rota gravada pode ser recuperada na abertura seguinte. O método automático usa a interface COM privada Audio Policy do Windows. Se ela não responder, a interface oferece o caminho manual.

Perfis e combinações são persistidos em `%LOCALAPPDATA%\JusSync`, com gravação atômica, arquivo anterior de reserva e exportação JSON. O log local é rotativo. A sessão remota, seus segredos e o PIN vivem na memória.

## Controle remoto

1. O Windows Network List Manager verifica que a interface IPv4 Wi-Fi está ativa, usa endereço privado e tem perfil **Privado**. O servidor faz o bind no IP dessa interface e escolhe uma porta livre de 48291 a 48322.
2. A URL do QR tem o IP e a porta mais um fragmento com ID aleatório, token de 192 bits e expiração. O fragmento não vai no pedido HTTP da página. O navegador usa seus dados no POST de pareamento e remove o fragmento depois de confirmar o PIN. O Android identifica o servidor em GET /connection, confirma o PIN pela interface nativa e carrega o painel com o cookie da sessão.
3. `POST /pair` valida a sub-rede, o Host, a origem, o token e o PIN. O convite é de uso único, vale cinco minutos e permite até oito tentativas com o token válido. O servidor devolve um cookie de sessão opaco de 256 bits com HttpOnly e SameSite Strict.
4. `GET /ws` exige a mesma origem e o cookie válido. Limita o tamanho e a frequência dos comandos. Cada comando segue para a mesma fila da interface WPF que controla o motor. O WebSocket publica o estado completo e confirma os comandos. GET /state e POST /command fornecem uma rota alternativa autenticada. A frequência dos comandos é limitada por sessão. O servidor mantém filas delimitadas para clientes lentos.
5. O aplicativo revoga sessões individuais, expira sessões em duas horas e encerra o acesso quando a interface privada muda. As regras do instalador limitam a entrada ao executável, TCP, sub-rede local, perfil Privado e interface sem fio. Em rede hostil, uma entidade com acesso ao tráfego pode observar comandos e credenciais porque não há TLS. Use uma rede Wi-Fi privada de confiança.

### Contrato WebSocket

| Direção | Mensagem ou ação | Campos |
| --- | --- | --- |
| Celular → notebook | `adjustDelay`, `setDelay`, `setVolume` | `action`, `id`, `value` |
| Celular → notebook | `setMuted` | `action`, `id`, `value` (0 ou 1) |
| Celular → notebook | `addOutput`, `removeOutput`, `setSource` | `action`, `id` |
| Celular → notebook | `setMode`, `setInputMode` | `action`, `name` |
| Celular → notebook | `click`, `calibrate`, `finishCalibration`, `start`, `stop`, `selectPair`, `refreshDevices` | `action` |
| Celular → notebook | `saveProfile`, `loadProfile` | `action`, `name` |
| Notebook → celular | `state` | `type`, `state` com saídas, delays, volume e estado |
| Notebook → celular | `ack` | `type`, `result` com `ok` e eventual `error` |

## Empacotamento e dependências

O instalador NSIS inclui uma publicação .NET 8 autossuficiente para Windows x64, NAudio.Wasapi e QRCoder. O aplicativo roda com os privilégios da conta. A elevação é usada na instalação para gravar em Arquivos de Programas e configurar o Firewall, quando selecionado. O VB-CABLE é obtido do fabricante e instalado separadamente. A voz sintetizada brasileira do teste audiovisual foi gerada com eSpeak NG e está incorporada como três WAVs.

- WASAPI e Core Audio são APIs do Windows. [Gravação em loopback](https://learn.microsoft.com/pt-br/windows/win32/coreaudio/loopback-recording)
- NAudio, licença MIT. [Projeto e licença](https://github.com/naudio/NAudio)
- QRCoder, licença MIT. [Projeto e licença](https://github.com/codebude/QRCoder)
- .NET e ASP.NET Core. [Notificações de terceiros do .NET](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT) · [Notificações do ASP.NET Core](https://github.com/dotnet/aspnetcore/blob/main/THIRD-PARTY-NOTICES.txt)
- WPF e NSIS. [Licença do WPF](https://github.com/dotnet/wpf/blob/main/LICENSE.TXT) · [Licença do NSIS](https://nsis.sourceforge.io/License)
