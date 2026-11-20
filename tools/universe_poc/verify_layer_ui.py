"""Exercise layer authoring in a real browser and isolated local storage."""

import json
from pathlib import Path
import shutil
import tempfile
import threading

from playwright.sync_api import expect, sync_playwright

from serve import UniverseServer


def main():
    prototype = Path(__file__).resolve().parent
    diagnostics = prototype / "diagnostics/browser"
    diagnostics.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="ui_", dir=prototype) as temporary:
        root = Path(temporary)
        shutil.copy2(prototype / "config.json", root / "config.json")
        shutil.copytree(prototype / "web", root / "web")
        server = UniverseServer(("127.0.0.1", 0), root)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            with sync_playwright() as playwright:
                browser = playwright.chromium.launch(channel="msedge", headless=True)
                page = browser.new_page(viewport={"width": 1280, "height": 960})
                errors = []
                page.on("pageerror", lambda error: errors.append(str(error)))
                page.goto(f"http://127.0.0.1:{server.server_port}")
                expect(page.locator("#type option")).to_have_count(2)
                for specification in server.collections.catalogue()["types"]:
                    page.locator("#role").select_option(specification["roles"][0])
                    page.locator("#type").select_option(specification["id"])
                    expect(page.locator("#layer-options input")).to_have_count(len(specification["layers"]))
                    for layer in specification["layers"]:
                        control = page.locator(f'#layer-options input[value="{layer["id"]}"]')
                        expect(control).to_be_checked(checked=layer["default_enabled"])

                page.locator("#role").select_option("planets")
                page.locator("#type").select_option("terran_wet")
                cloud = page.locator('#layer-options input[value="Cloud"]')
                cloud.focus()
                page.keyboard.press("Space")
                expect(cloud).not_to_be_checked()
                expect(page.locator("#workshop-control-help")).to_contain_text("Cloud")
                page.locator("#reset-colors").click()
                expect(cloud).not_to_be_checked()
                page.locator("#capture").click()
                expect(page.locator("#frames .frame-card")).to_have_count(9, timeout=180000)
                page.locator('#frames input[data-frame="1"]').check()
                expect(page.locator("#accept")).to_be_enabled()
                cloud.check()
                expect(page.locator("#accept")).to_be_disabled()
                cloud.uncheck()
                for control in page.locator("#sizes input").all():
                    control.set_checked(control.input_value() == "small")
                page.locator("#accept").click()
                expect(page.locator("#counts")).to_contain_text("1 accepted", timeout=30000)
                page.locator("#preset-name").fill("Layer visibility check")
                with page.expect_response(lambda response: response.url.endswith("/api/save")) as response:
                    page.locator("#save").click()
                saved = response.value.json()
                manifest = server.collections.store.load(saved["preset_id"], saved["revision"])
                assert manifest["entries"][0]["recipe"]["layers"] == {"Land": True, "Cloud": False}

                page.locator("#role").select_option("suns")
                page.locator("#generator-tab").click()
                page.locator("#preset-select").select_option(saved["preset_id"])
                page.locator("#load").click()
                expect(page.locator("#counts")).to_contain_text("1 accepted")
                page.get_by_role("button", name="Use recipe", exact=True).click()
                expect(page.locator("#type")).to_have_value("terran_wet")
                expect(cloud).not_to_be_checked()
                expect(page.locator('#layer-options input[value="Land"]')).to_be_checked()
                assert server.collections.store.load(saved["preset_id"], saved["revision"]) == manifest
                page.screenshot(path=str(diagnostics / "layers.png"), full_page=True)
                page.set_viewport_size({"width": 390, "height": 844})
                page.wait_for_function("() => document.documentElement.scrollWidth <= innerWidth")
                assert not errors, errors
                expect(page.locator("#error")).to_be_hidden()
                browser.close()
        finally:
            server.shutdown()
            server.server_close()
            thread.join()
    print("Layer browser verification passed")


if __name__ == "__main__":
    main()
