package com.jus.jussync.remote;

import android.Manifest;
import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.ConnectivityManager;
import android.net.LinkAddress;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.text.InputFilter;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.InputMethodManager;
import android.webkit.CookieManager;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import com.jus.jussync.control.R;
import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.net.ConnectException;
import java.net.NoRouteToHostException;
import java.net.SocketTimeoutException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONException;

public final class MainActivity extends Activity {
    private static final int CAMERA_REQUEST = 42;
    private static final int BACKGROUND = 0xff10131b, PANEL = 0xff181e2a;
    private static final int TEXT = 0xfff2f4fa, MUTED = 0xffb0bdd1;
    private static final int ACCENT = 0xffa0baff, WARN = 0xffffafb8;
    private static final String LAST_ADDRESS = "lastAddress";
    private SharedPreferences preferences;
    private ConnectivityManager connectivity;
    private LinearLayout root;
    private EditText addressField;
    private TextView message;
    private QrScanner scanner;
    private WebView control;
    private final ExecutorService requests = Executors.newSingleThreadExecutor();
    private int navigation;
    private boolean onHome;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        preferences = getSharedPreferences("remote", MODE_PRIVATE);
        connectivity = getSystemService(ConnectivityManager.class);
        showHome("");
    }

    private void showHome(String note) {
        closeConnection();
        onHome = true;
        LinearLayout screen = newScreen();
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        screen.addView(scroll, new LinearLayout.LayoutParams(-1, -1));
        LinearLayout form = new LinearLayout(this);
        form.setOrientation(LinearLayout.VERTICAL);
        form.setPadding(dp(23), dp(23), dp(23), dp(25));
        scroll.addView(form);

        LinearLayout identity = new LinearLayout(this);
        identity.setGravity(Gravity.CENTER_VERTICAL);
        ImageView icon = new ImageView(this);
        icon.setImageResource(R.drawable.jus_sync_icon);
        identity.addView(icon, new LinearLayout.LayoutParams(dp(48), dp(48)));
        TextView brand = label("JUS SYNC", 27, TEXT, true);
        brand.setLetterSpacing(.10f);
        LinearLayout.LayoutParams brandSize = new LinearLayout.LayoutParams(-2, -2);
        brandSize.setMarginStart(dp(10));
        identity.addView(brand, brandSize);
        form.addView(identity);
        add(form, label("Controle no celular", 31, TEXT, true), 25);
        add(form, label("No Jus Sync do notebook, abra Conectar celular. Use a mesma rede Wi-Fi privada nos dois aparelhos.", 16, MUTED, false), 8);

        Button scan = button("Ler QR do notebook", true);
        scan.setOnClickListener(view -> requestScanner());
        add(form, scan, 21);

        LinearLayout manual = new LinearLayout(this);
        manual.setOrientation(LinearLayout.VERTICAL);
        manual.setPadding(dp(15), dp(14), dp(15), dp(15));
        manual.setBackground(rounded(PANEL, 16, 0xff30394c));
        add(manual, label("Link de pareamento", 17, TEXT, true), 0);

        addressField = new EditText(this);
        addressField.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        addressField.setSingleLine(true);
        addressField.setHint("Cole o link copiado no notebook");
        addressField.setTextColor(TEXT);
        addressField.setHintTextColor(MUTED);
        addressField.setSelectAllOnFocus(true);
        addressField.setContentDescription("Link de pareamento");
        add(manual, addressField, 5);

        LinearLayout actions = new LinearLayout(this);
        Button paste = button("Colar link", false);
        paste.setOnClickListener(view -> pasteLink());
        actions.addView(paste, new LinearLayout.LayoutParams(0, -2, 1));
        Button connect = button("Abrir controle", false);
        connect.setOnClickListener(view -> openLink(addressField.getText().toString()));
        LinearLayout.LayoutParams connectSize = new LinearLayout.LayoutParams(0, -2, 1);
        connectSize.setMarginStart(dp(8));
        actions.addView(connect, connectSize);
        add(manual, actions, 8);
        add(form, manual, 15);

        String recent = preferences.getString(LAST_ADDRESS, "");
        if (!recent.isEmpty()) {
            Button reopen = button("Reabrir último controle", false);
            reopen.setOnClickListener(view -> openLink(recent));
            add(form, reopen, 10);
        }

        message = label(note, 14, WARN, false);
        message.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(form, message, 9);
    }

    private void pasteLink() {
        ClipboardManager clipboard = getSystemService(ClipboardManager.class);
        ClipData contents = clipboard == null ? null : clipboard.getPrimaryClip();
        if (contents == null || contents.getItemCount() == 0 || contents.getItemAt(0).getText() == null) {
            message.setText("Copie o link na janela do Jus Sync do notebook e transfira-o para este celular.");
            return;
        }
        addressField.setText(contents.getItemAt(0).getText());
    }

    private void requestScanner() {
        if (!getPackageManager().hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY)) {
            message.setText("Câmera indisponível. Use o link de pareamento.");
            return;
        }
        if (checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) showScanner();
        else requestPermissions(new String[]{Manifest.permission.CAMERA}, CAMERA_REQUEST);
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(request, permissions, grants);
        if (request != CAMERA_REQUEST) return;
        if (grants.length != 0 && grants[0] == PackageManager.PERMISSION_GRANTED) showScanner();
        else message.setText("Você também pode parear colando o link copiado no notebook.");
    }

    private void showScanner() {
        hideKeyboard();
        closeConnection();
        onHome = false;
        LinearLayout screen = newScreen();
        screen.addView(toolbar("Ler QR"));
        TextView guide = label("Enquadre o QR de Conectar celular na janela do notebook.", 15, MUTED, false);
        guide.setPadding(dp(16), dp(8), dp(16), dp(14));
        screen.addView(guide);
        scanner = new QrScanner(this, new QrScanner.Listener() {
            @Override public boolean open(String text) { return openLink(text); }
            @Override public void unavailable() { showHome("A câmera está indisponível. Use o link de pareamento."); }
        });
        message = guide;
        screen.addView(scanner, new LinearLayout.LayoutParams(-1, 0, 1));
        scanner.resume();
    }

    private boolean openLink(String value) {
        PairingAddress invitation = PairingAddress.parse(value);
        if (invitation == null) {
            message.setText("Use o QR ou o link de pareamento exibido no Jus Sync do notebook.");
            return false;
        }
        Network wifi = findWifi(invitation);
        if (wifi == null) {
            message.setText("O endereço fica fora da rede Wi-Fi deste celular. Confira se o notebook e o celular estão na mesma rede.");
            return false;
        }

        hideKeyboard();
        closeConnection();
        onHome = false;
        if (invitation.session == null) {
            showControl(invitation, wifi);
        } else {
            showPin(invitation, wifi);
        }
        return true;
    }

    private void showPin(PairingAddress invitation, Network wifi) {
        LinearLayout screen = newScreen();
        screen.addView(toolbar("Parear celular"));
        ScrollView scroll = new ScrollView(this);
        screen.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        LinearLayout form = new LinearLayout(this);
        form.setOrientation(LinearLayout.VERTICAL);
        form.setPadding(dp(22), dp(21), dp(22), dp(22));
        scroll.addView(form);
        add(form, label("Confirme o PIN", 29, TEXT, true), 0);
        add(form, label("Digite os seis dígitos que aparecem abaixo do QR na tela do Jus Sync.", 16, MUTED, false), 8);
        add(form, label(invitation.address, 13, ACCENT, false), 10);
        EditText pin = new EditText(this);
        pin.setSingleLine(true);
        pin.setInputType(InputType.TYPE_CLASS_NUMBER);
        pin.setFilters(new InputFilter[]{new InputFilter.LengthFilter(6)});
        pin.setTextColor(TEXT);
        pin.setHintTextColor(MUTED);
        pin.setHint("PIN de 6 dígitos");
        pin.setContentDescription("PIN de seis dígitos");
        pin.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        add(form, pin, 13);
        Button connect = button("Parear e abrir controle", true);
        add(form, connect, 12);
        TextView status = label("", 14, WARN, false);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(form, status, 8);
        connect.setOnClickListener(view -> {
            String code = pin.getText().toString();
            if (!code.matches("[0-9]{6}")) {
                status.setText("Digite os seis dígitos do PIN.");
                return;
            }
            hideKeyboard();
            connect.setEnabled(false);
            status.setText("Conectando ao notebook…");
            int current = navigation;
            requests.execute(() -> {
                try {
                    LocalPairing.verifyHost(wifi, invitation);
                    String cookie = LocalPairing.pair(wifi, invitation, code, Build.MODEL);
                    runOnUiThread(() -> {
                        if (current != navigation || isFinishing()) return;
                        saveSession(invitation, wifi, cookie);
                    });
                } catch (IOException | JSONException | SecurityException exception) {
                    runOnUiThread(() -> {
                        if (current != navigation || isFinishing()) return;
                        connect.setEnabled(true);
                        status.setText(pairingError(exception));
                    });
                }
            });
        });
    }

    private String pairingError(Exception exception) {
        if (exception instanceof ConnectException || exception instanceof SocketTimeoutException ||
                exception instanceof NoRouteToHostException || exception instanceof SecurityException)
            return "O notebook não respondeu. Abra Conectar celular, confira o mesmo Wi-Fi e o perfil Privado no Windows.";
        if (exception instanceof JSONException) return "O endereço não respondeu como Jus Sync. Leia um QR novo.";
        String detail = exception.getMessage();
        if (detail != null && (detail.startsWith("PIN ") || detail.startsWith("O ") ||
                detail.startsWith("A ") || detail.startsWith("Atualize"))) return detail;
        return "A conexão Wi-Fi caiu. Confira a rede e tente novamente com o QR do notebook.";
    }

    private void saveSession(PairingAddress invitation, Network wifi, String cookie) {
        int current = navigation;
        try {
            CookieManager cookies = CookieManager.getInstance();
            cookies.setAcceptCookie(true);
            cookies.setCookie(invitation.address, cookie, accepted -> {
                if (current != navigation || isFinishing()) return;
                if (!accepted) {
                    showHome("O Android não guardou a sessão. Gere um QR novo no notebook.");
                    return;
                }
                cookies.flush();
                preferences.edit().putString(LAST_ADDRESS, invitation.address).apply();
                showControl(invitation, wifi);
            });
        } catch (RuntimeException exception) {
            showHome("O componente Android System WebView está indisponível. Ative-o nas configurações.");
        }
    }

    private void showControl(PairingAddress invitation, Network wifi) {
        if (!connectivity.bindProcessToNetwork(wifi)) {
            showHome("O Android perdeu a conexão com o Wi-Fi. Conecte-se e tente novamente.");
            return;
        }

        try {
            LinearLayout screen = newScreen();
            screen.addView(toolbar("Controle de áudio"));
            control = new WebView(this);
            control.setBackgroundColor(BACKGROUND);
            WebSettings settings = control.getSettings();
            settings.setJavaScriptEnabled(true);
            settings.setAllowFileAccess(false);
            settings.setAllowContentAccess(false);
            settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
            settings.setCacheMode(WebSettings.LOAD_NO_CACHE);
            settings.setSupportMultipleWindows(false);
            settings.setJavaScriptCanOpenWindowsAutomatically(false);
            CookieManager.getInstance().setAcceptThirdPartyCookies(control, false);
            control.setWebViewClient(new PrivateWebClient(invitation.address));
            screen.addView(control, new LinearLayout.LayoutParams(-1, 0, 1));
            control.loadUrl(invitation.address + "/");
        } catch (RuntimeException exception) {
            showHome("O Android não conseguiu abrir o componente WebView. Confira se ele está ativo nas configurações do celular.");
        }
    }

    @SuppressWarnings("deprecation")
    private Network findWifi(PairingAddress invitation) {
        if (connectivity == null) return null;
        for (Network network : connectivity.getAllNetworks()) {
            NetworkCapabilities types = connectivity.getNetworkCapabilities(network);
            if (types == null || !types.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                    || types.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) continue;
            LinkProperties links = connectivity.getLinkProperties(network);
            if (links == null) continue;
            for (LinkAddress address : links.getLinkAddresses()) {
                if (invitation.matchesSubnet(address.getAddress().getAddress(), address.getPrefixLength()))
                    return network;
            }
        }
        return null;
    }

    private final class PrivateWebClient extends WebViewClient {
        private final String authority;

        PrivateWebClient(String origin) { authority = Uri.parse(origin).getEncodedAuthority(); }

        private boolean allowed(Uri uri) {
            return "http".equals(uri.getScheme()) && authority.equals(uri.getEncodedAuthority());
        }

        @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            return !allowed(request.getUrl());
        }

        @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
            if (allowed(request.getUrl())) return null;
            return new WebResourceResponse("text/plain", "UTF-8", new ByteArrayInputStream(new byte[0]));
        }

        @Override public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
            if (request.isForMainFrame() && view == control) view.post(() -> {
                if (view == control)
                    showHome("O notebook não respondeu. Abra Conectar celular no Jus Sync e confira o Wi-Fi privado.");
            });
        }

        @Override public boolean onRenderProcessGone(WebView view, android.webkit.RenderProcessGoneDetail detail) {
            if (view == control) showHome("O controle foi fechado pelo Android. Abra o último controle para voltar.");
            return true;
        }
    }

    private void closeConnection() {
        navigation++;
        if (scanner != null) {
            scanner.release();
            scanner = null;
        }
        if (control != null) {
            WebView old = control;
            control = null;
            old.stopLoading();
            if (old.getParent() instanceof LinearLayout) ((LinearLayout) old.getParent()).removeView(old);
            old.destroy();
        }
        if (connectivity != null && connectivity.getBoundNetworkForProcess() != null)
            connectivity.bindProcessToNetwork(null);
    }

    @Override protected void onPause() {
        if (scanner != null) scanner.pause();
        super.onPause();
    }

    @Override protected void onResume() {
        super.onResume();
        if (scanner != null) scanner.resume();
    }

    @Override protected void onDestroy() {
        closeConnection();
        requests.shutdownNow();
        super.onDestroy();
    }

    @Override @SuppressWarnings("deprecation") public void onBackPressed() {
        if (!onHome) showHome("");
        else super.onBackPressed();
    }

    private LinearLayout newScreen() {
        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(BACKGROUND);
        root.setOnApplyWindowInsetsListener((view, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets safe = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                view.setPadding(safe.left, safe.top, safe.right, safe.bottom);
            } else {
                view.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                        insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            }
            return insets;
        });
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false);
        setContentView(root);
        root.requestApplyInsets();
        return root;
    }

    private LinearLayout toolbar(String title) {
        LinearLayout toolbar = new LinearLayout(this);
        toolbar.setGravity(Gravity.CENTER_VERTICAL);
        toolbar.setPadding(dp(10), dp(5), dp(14), dp(8));
        toolbar.setBackgroundColor(PANEL);
        Button back = button("Voltar", false);
        back.setOnClickListener(view -> showHome(""));
        toolbar.addView(back);
        TextView label = label(title, 19, TEXT, true);
        label.setPadding(dp(12), 0, 0, 0);
        toolbar.addView(label);
        return toolbar;
    }

    private void hideKeyboard() {
        View focus = getCurrentFocus();
        if (focus != null) getSystemService(InputMethodManager.class).hideSoftInputFromWindow(focus.getWindowToken(), 0);
    }

    private void add(LinearLayout container, View child, int top) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(-1, -2);
        params.topMargin = dp(top);
        container.addView(child, params);
    }

    private TextView label(String value, int size, int color, boolean bold) {
        TextView result = new TextView(this);
        result.setText(value);
        result.setTextSize(size);
        result.setTextColor(color);
        if (bold) result.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return result;
    }

    private Button button(String value, boolean primary) {
        Button button = new Button(this);
        button.setAllCaps(false);
        button.setText(value);
        button.setTextSize(15);
        button.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        button.setTextColor(primary ? 0xff121c32 : TEXT);
        button.setMinHeight(dp(49));
        button.setPadding(dp(10), dp(9), dp(10), dp(9));
        button.setBackground(rounded(primary ? ACCENT : 0xff222c3e, 11, primary ? ACCENT : 0xff3a4863));
        return button;
    }

    private GradientDrawable rounded(int fill, int radius, int stroke) {
        GradientDrawable rectangle = new GradientDrawable();
        rectangle.setColor(fill);
        rectangle.setCornerRadius(dp(radius));
        rectangle.setStroke(dp(1), stroke);
        return rectangle;
    }

    private int dp(float size) {
        return Math.round(size * getResources().getDisplayMetrics().density);
    }
}
