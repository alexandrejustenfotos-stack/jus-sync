package com.jus.jussync.remote;

public final class PairingAddressTest {
    public static void main(String[] args) {
        String origin = "http://192.168.0.25:48291";
        String invite = origin + "/#sid=0123456789ABCDEF&token=0123456789abcdef0123456789abcdef&exp=1929877654";
        PairingAddress parsed = PairingAddress.parse(invite);
        require(parsed != null && invite.equals(parsed.link) && origin.equals(parsed.address));
        require("0123456789ABCDEF".equals(parsed.session));
        require("0123456789abcdef0123456789abcdef".equals(parsed.token));
        require(PairingAddress.parse(origin) != null);
        require(PairingAddress.parse("http://10.0.0.42:48322") != null);
        require(PairingAddress.parse("http://172.16.3.42:48301") != null);
        require(PairingAddress.parse("http://172.31.3.42:48322") != null);
        require(PairingAddress.parse("http://172.32.3.42:48322") == null);
        require(PairingAddress.parse("http://8.8.8.8:48291") == null);
        require(PairingAddress.parse("http://192.168.0.25:80") == null);
        require(PairingAddress.parse("http://192.168.0.025:48291") == null);
        require(PairingAddress.parse(origin + "/#sid=abc") == null);
        require(PairingAddress.parse(origin + "/?port=1") == null);
        require(PairingAddress.parse(origin + "/other") == null);
        require(parsed.matchesSubnet(new byte[]{(byte) 192, (byte) 168, 0, 12}, 24));
        require(!parsed.matchesSubnet(new byte[]{(byte) 192, (byte) 168, 1, 12}, 24));
        System.out.println("OK · QR compatível, faixa de portas, redes privadas e sub-rede Wi-Fi.");
    }

    private static void require(boolean condition) {
        if (!condition) throw new IllegalStateException("Regra do endereço de pareamento falhou.");
    }
}
