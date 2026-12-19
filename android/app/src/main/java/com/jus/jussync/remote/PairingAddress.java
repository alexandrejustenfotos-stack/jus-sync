package com.jus.jussync.remote;

import java.net.URI;
import java.net.URISyntaxException;
import java.util.regex.Pattern;

final class PairingAddress {
    private static final Pattern INVITE = Pattern.compile(
            "sid=[A-Za-z0-9_-]{16}&token=[A-Za-z0-9_-]{32}&exp=[0-9]{9,12}");
    private static final Pattern OCTET = Pattern.compile("0|[1-9][0-9]{0,2}");
    private static final int FIRST_PORT = 48291;
    private static final int LAST_PORT = 48322;

    final String address;
    final String link;
    final byte[] ipv4;
    final String session;
    final String token;

    private PairingAddress(String address, String fragment, byte[] ipv4) {
        this.address = address;
        this.link = address + "/" + (fragment == null ? "" : "#" + fragment);
        this.ipv4 = ipv4;
        session = fragment == null ? null : fragment.substring(4, 20);
        token = fragment == null ? null : fragment.substring(27, 59);
    }

    static PairingAddress parse(String value) {
        if (value == null || value.trim().length() > 300) return null;
        try {
            URI uri = new URI(value.trim());
            String path = uri.getRawPath();
            String fragment = uri.getRawFragment();
            if (!"http".equals(uri.getScheme()) || uri.getHost() == null || uri.getRawUserInfo() != null
                    || uri.getRawQuery() != null || !(path == null || path.isEmpty() || "/".equals(path))
                    || uri.getPort() < FIRST_PORT || uri.getPort() > LAST_PORT
                    || (fragment != null && !INVITE.matcher(fragment).matches())) return null;
            byte[] ipv4 = privateAddress(uri.getHost());
            if (ipv4 == null) return null;
            return new PairingAddress("http://" + uri.getHost() + ":" + uri.getPort(), fragment, ipv4);
        } catch (URISyntaxException exception) {
            return null;
        }
    }

    private static byte[] privateAddress(String host) {
        String[] fields = host.split("\\.", -1);
        if (fields.length != 4) return null;
        byte[] bytes = new byte[4];
        for (int i = 0; i < bytes.length; i++) {
            if (!OCTET.matcher(fields[i]).matches()) return null;
            int number = Integer.parseInt(fields[i]);
            if (number > 255) return null;
            bytes[i] = (byte) number;
        }
        int first = bytes[0] & 255;
        int second = bytes[1] & 255;
        boolean privateAddress = first == 10 || (first == 172 && second >= 16 && second <= 31)
                || (first == 192 && second == 168);
        return privateAddress ? bytes : null;
    }

    boolean matchesSubnet(byte[] other, int prefix) {
        if (other.length != 4 || prefix < 1 || prefix > 32) return false;
        int remaining = prefix;
        for (int i = 0; i < ipv4.length && remaining > 0; i++) {
            int compared = Math.min(remaining, 8);
            int mask = (0xff << (8 - compared)) & 0xff;
            if (((ipv4[i] ^ other[i]) & mask) != 0) return false;
            remaining -= compared;
        }
        return true;
    }
}
