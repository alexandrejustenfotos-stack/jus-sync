package com.jus.jussync.remote;

import android.net.Network;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.Proxy;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.regex.Pattern;
import org.json.JSONException;
import org.json.JSONObject;

final class LocalPairing {
    private static final Pattern COOKIE = Pattern.compile(
            "JusSyncSession=[A-Za-z0-9_-]{43};.*", Pattern.DOTALL);

    static void verifyHost(Network network, PairingAddress address) throws IOException, JSONException {
        HttpURLConnection connection = open(network, address, "/connection");
        try {
            int status = connection.getResponseCode();
            if (status == 404) throw new IOException("Atualize o Jus Sync do notebook para a versão 1.1.0.");
            if (status != 200) throw new IOException("O acesso remoto do notebook está indisponível. Gere um QR novo.");
            JSONObject host = read(connection.getInputStream());
            if (!"JusSync".equals(host.optString("app")) || host.optInt("protocol") != 2)
                throw new IOException("O notebook precisa do Jus Sync 1.1.0 para usar este controle.");
        } finally {
            connection.disconnect();
        }
    }

    static String pair(Network network, PairingAddress address, String pin, String phone) throws IOException, JSONException {
        HttpURLConnection connection = open(network, address, "/pair");
        try {
            byte[] body = new JSONObject().put("session", address.session).put("token", address.token)
                    .put("pin", pin).put("name", phone).toString().getBytes(StandardCharsets.UTF_8);
            connection.setRequestMethod("POST");
            connection.setRequestProperty("Origin", address.address);
            connection.setRequestProperty("Content-Type", "application/json");
            connection.setFixedLengthStreamingMode(body.length);
            connection.setDoOutput(true);
            try (OutputStream stream = connection.getOutputStream()) {
                stream.write(body);
            }
            int status = connection.getResponseCode();
            if (status != 200) {
                String message = read(connection.getErrorStream()).optString("error",
                        "O pareamento não foi aceito. Gere um QR novo no notebook.");
                throw new IOException(message);
            }
            String cookie = connection.getHeaderField("Set-Cookie");
            if (cookie == null || !COOKIE.matcher(cookie).matches())
                throw new IOException("A sessão não foi recebida. Gere um QR novo no notebook.");
            return cookie;
        } finally {
            connection.disconnect();
        }
    }

    private static HttpURLConnection open(Network network, PairingAddress address, String path) throws IOException {
        URL url = new URL(address.address + path);
        HttpURLConnection connection = (HttpURLConnection) network.openConnection(url, Proxy.NO_PROXY);
        connection.setInstanceFollowRedirects(false);
        connection.setUseCaches(false);
        connection.setConnectTimeout(4000);
        connection.setReadTimeout(4000);
        return connection;
    }

    private static JSONObject read(InputStream input) throws IOException, JSONException {
        if (input == null) return new JSONObject();
        try (InputStream stream = input; ByteArrayOutputStream data = new ByteArrayOutputStream()) {
            byte[] chunk = new byte[512];
            int count;
            while ((count = stream.read(chunk)) != -1) {
                if (data.size() + count > 4096) throw new IOException("Resposta de pareamento inválida.");
                data.write(chunk, 0, count);
            }
            return new JSONObject(data.toString("UTF-8"));
        }
    }
}
