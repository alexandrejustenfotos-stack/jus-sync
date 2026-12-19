# Jus Sync

**One audio source. Multiple outputs. Your timing.**

Independent Windows audio utility with an Android remote, developed by Alexandre Justen under JUS LABS.

Jus Sync routes audio to separate outputs — for example, an HDMI-connected television and a Bluetooth speaker — with independent volume, mute and adjustable delay. It is intended to help users align playback across devices that have different hardware latency.

## Features

- Windows multi-output audio routing and per-output calibration.
- Adjustable fractional-millisecond delay settings, click tests and saved profiles.
- Android remote control with QR/PIN pairing over a trusted local network.
- Local operation with no cloud account required by Jus Sync.

The source is version **1.2.0** (Windows) and remote version **1.1.0** (Android). Exact acoustic synchronization depends on hardware, drivers and the listening environment.

## Build and test

Install the .NET 8 SDK on Windows, then run:

```powershell
dotnet build JusSync.sln -c Release
dotnet run --project tests/JusSync.Checks -c Release
```

See [Android build instructions](android/README.md) for the remote, [architecture](docs/ARQUITETURA.md) and [hardware validation checklist](docs/TESTES_REAIS.md) for details. No installers are attached to this initial source repository.

## Português (Brasil)

Jus Sync distribui áudio para diferentes dispositivos conectados ao Windows. Controle mudo, volume e atraso por saída, ajuste a sincronia pelos cliques de calibração e use o celular Android como controle remoto.

- [Documentação e instalação em português](README.pt-BR.md)
- [Alterações por versão](docs/CHANGELOG.md)
- [Validação da versão](docs/VALIDACAO.md)

## Security and status

The remote uses authenticated local HTTP, not HTTPS. Use only a trusted private Wi-Fi network; do not expose the control port to the internet. See [security reporting](SECURITY.md).

This repository is newly opened for collaboration. Static format checks have been performed; the full Windows and Android builds and hardware tests must be independently reproduced on their target platforms. No adoption or download statistics are claimed.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Reproducible feedback, documentation improvements, audio-device compatibility reports and tests are welcome.

## License

Original project code is available under the [MIT License](LICENSE). See [third-party notices](THIRD_PARTY.md) for dependency licenses.
