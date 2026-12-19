# Jus Sync Remoto 1.1.0

Companheiro do Jus Sync 1.1.0 para Windows. Gere o QR em **Conectar celular** no notebook. No Android, toque em **Ler QR do notebook** e digite o PIN exibido no Windows. Ambos devem estar no mesmo Wi-Fi e o perfil da rede do notebook deve ser **Privado**.

O painel abre após a confirmação do PIN. Controle o mudo, volume e atraso de cada saída, selecione TV + Alexa, inicie ou pare a reprodução, calibre e salve perfis. O áudio toca diretamente nas saídas do notebook.

O pacote usa o identificador `com.jus.jussync.control` e aparece como **Jus Sync Remoto**. Pode ser instalado ao lado do Jus Sync Controle anterior.

## Build

Use JDK 17 ou superior, plataforma Android 36, Build Tools 36.0.0, Bash e o JAR ZXing Core 3.5.4. Use seu próprio keystore de Android e preserve a mesma chave para atualizações sob o mesmo pacote.

- `ANDROID_SDK_ROOT` aponta para o SDK.
- `JUSSYNC_ZXING_JAR` aponta para o JAR do ZXing.
- `JUSSYNC_APK_KEYSTORE` aponta para a chave de assinatura.
- `JUSSYNC_APK_KEY_ALIAS` define o alias e usa `jussync-android` por padrão.
- `JUSSYNC_APK_PASSWORD` fornece a senha durante a compilação.

Execute `bash build-apk.sh JusSync_V1.1.0_Android.apk`. O script verifica a assinatura e o alinhamento do APK. [ZXing Core, Maven Central](https://repo.maven.apache.org/maven2/com/google/zxing/core/3.5.4/)

O teste em `tests/PairingAddressTest.java` valida o formato de convite do Jus Sync e as condições de endereço e sub-rede. A extração do APK, a atividade inicial e a assinatura v2/v3 foram conferidas. O QR foi lido com imagens YUV simuladas em duas orientações. A instalação e o uso da câmera num celular físico ficam para a bancada.
