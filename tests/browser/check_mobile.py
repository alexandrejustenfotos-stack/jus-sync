from pathlib import Path
import argparse
import json
import subprocess
from playwright.sync_api import sync_playwright, expect

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser(description="Verifica o painel do Jus Sync em um navegador móvel emulado.")
parser.add_argument("--dotnet", default="dotnet")
parser.add_argument("--browser")
parser.add_argument("--screenshots", type=Path)
args = parser.parse_args()
if args.screenshots:
    args.screenshots.mkdir(parents=True, exist_ok=True)


def check(browser, fallback):
    runner = subprocess.Popen(
        [args.dotnet, root / "tests/JusSync.Checks/bin/Release/net8.0/JusSync.Checks.dll", "--browser-fixture"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
    )
    try:
        invite = json.loads(runner.stdout.readline())
        context = browser.new_context(
            viewport={"width": 360, "height": 780}, is_mobile=True, has_touch=True,
            device_scale_factor=2, user_agent="Mozilla/5.0 (Linux; Android 16) AppleWebKit/537.36 Chrome/141.0 Mobile Safari/537.36",
        )
        context.add_init_script("Date.now = () => 4102444800000;")
        if fallback:
            context.add_init_script("Object.defineProperty(window, 'WebSocket', { value: undefined });")
        page = context.new_page()
        errors = []
        web_sockets = []
        transfers = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("websocket", lambda socket: web_sockets.append(socket.url))
        page.on("request", lambda request: transfers.append(request.url))
        page.on("dialog", lambda dialog: dialog.accept())
        page.goto(invite["link"], wait_until="domcontentloaded")
        pair = page.get_by_role("button", name="Parear", exact=True)
        pin = page.get_by_label("PIN", exact=True)
        expect(pair).to_be_visible()
        pin.fill("111111" if invite["pin"] == "000000" else "000000")
        pair.click()
        expect(page.get_by_role("alert")).to_contain_text("PIN incorreto")
        assert "token=" in page.url
        page.reload(wait_until="domcontentloaded")
        expect(pair).to_be_visible()
        if args.screenshots and not fallback:
            page.screenshot(path=args.screenshots / "mobile-pareamento.png")
        pin.fill(invite["pin"])
        page.get_by_label("Nome deste celular").fill("Galaxy A54 · teste")
        pair.click()
        expect(page.get_by_text("2 dispositivos conectados")).to_be_visible()
        expect(page.get_by_role("heading", name="TV da Sala")).to_be_visible()
        expect(page.get_by_role("heading", name="Alexa Echo Dot")).to_be_visible()
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        assert page.evaluate('location.hash === ""')
        page.reload(wait_until="domcontentloaded")
        expect(page.get_by_text("Conectado", exact=True)).to_be_visible()
        page.get_by_role("button", name="Iniciar áudio").click()
        expect(page.get_by_text("Áudio do Windows ativo", exact=True)).to_be_visible()

        def card(name):
            return page.locator("article").filter(has=page.get_by_role("heading", name=name, exact=True))

        tv = card("TV da Sala")
        echo = card("Alexa Echo Dot")
        step = tv.get_by_label("Passo do ajuste")
        expect(step).to_have_value("25")
        tv.get_by_role("button", name="Aumentar atraso").click()
        expect(tv.get_by_text("+275 ms", exact=True)).to_be_visible()
        step.select_option("0.25")
        tv.get_by_role("button", name="Aumentar atraso").click()
        expect(tv.get_by_text("+275,25 ms", exact=True)).to_be_visible()
        tv.get_by_role("button", name="Diminuir atraso").click()
        expect(tv.get_by_text("+275 ms", exact=True)).to_be_visible()
        exact = tv.get_by_label("Valor exato em milissegundos")
        exact.fill("275,251")
        tv.get_by_role("button", name="Aplicar", exact=True).click()
        expect(tv.get_by_role("alert")).to_contain_text("até duas casas decimais")
        expect(tv.get_by_text("+275 ms", exact=True)).to_be_visible()
        exact.fill("268,42")
        tv.get_by_role("button", name="Aplicar", exact=True).click()
        expect(tv.get_by_text("+268,42 ms", exact=True)).to_be_visible()
        expect(exact).to_have_value("268,42")
        expect(echo.get_by_text("+0 ms", exact=True)).to_be_visible()
        tv.get_by_role("slider", name="Volume").press("ArrowLeft")
        expect(tv.locator(".volumeValue")).to_have_text("79%")
        expect(echo.locator(".volumeValue")).to_have_text("80%")
        tv.get_by_role("button", name="Mutar em TV da Sala").click()
        expect(tv.get_by_role("button", name="Ativar som em TV da Sala")).to_be_visible()
        expect(echo.get_by_role("button", name="Mutar em Alexa Echo Dot")).to_be_visible()
        echo.get_by_role("button", name="Mutar em Alexa Echo Dot").click()
        tv.get_by_role("button", name="Ativar som em TV da Sala").click()
        expect(tv.get_by_role("button", name="Mutar em TV da Sala")).to_be_visible()
        expect(echo.get_by_role("button", name="Ativar som em Alexa Echo Dot")).to_be_visible()

        page.get_by_label("Como tocar").select_option("bluetooth")
        expect(tv.get_by_text("Em espera", exact=True)).to_be_visible()
        expect(exact).to_be_disabled()
        page.get_by_label("Como tocar").select_option("together")
        expect(tv.get_by_text("Reproduzindo", exact=True)).to_be_visible()
        page.get_by_label("Saídas disponíveis no notebook").select_option("usb")
        page.get_by_role("button", name="Adicionar", exact=True).click()
        usb = card("Caixa USB")
        expect(usb).to_be_visible()
        usb.get_by_role("button", name="Mutar em Caixa USB").click()
        expect(usb.get_by_role("button", name="Ativar som em Caixa USB")).to_be_visible()
        usb.get_by_role("button", name="Remover saída").click()
        expect(usb).to_have_count(0)
        page.get_by_role("button", name="Calibrar", exact=True).click()
        expect(page.get_by_role("heading", name="Ajuste a sincronia")).to_be_visible()
        if args.screenshots and not fallback:
            page.screenshot(path=args.screenshots / "mobile-controle.png", full_page=True)
        page.get_by_role("button", name="Encerrar e salvar").click()
        expect(page.get_by_role("heading", name="Ajuste a sincronia")).to_be_hidden()
        page.get_by_role("button", name="Salvar perfil", exact=True).click()
        page.get_by_label("Nome do perfil").fill("TV Sala + Alexa")
        page.get_by_role("button", name="Salvar", exact=True).click()
        expect(page.get_by_label("Carregar perfil").locator("option").last).to_have_text("TV Sala + Alexa")
        page.get_by_role("button", name="Parar áudio", exact=True).click()
        expect(page.get_by_text("Áudio parado", exact=True)).to_be_visible()
        assert not errors, errors
        assert bool(web_sockets) != fallback, web_sockets
        assert any(url.endswith("/command") for url in transfers) == fallback, transfers[-12:]
        context.close()
        mode = "HTTP sem WebSocket" if fallback else "WebSocket"
        print(f"OK · painel de 360 px via {mode}. PIN, recarga, passos de 25 e 0,25 ms, entrada com vírgula, mudo, prioridade, saídas, calibração e perfil.")
    finally:
        runner.communicate("\n", timeout=10)


with sync_playwright() as playwright:
    browser = playwright.chromium.launch(executable_path=args.browser, headless=True, args=["--no-sandbox"])
    check(browser, False)
    check(browser, True)
