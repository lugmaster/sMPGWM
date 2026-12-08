"""Check schema forms in Chromium against a temporary authoring database."""

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from urllib.request import urlopen

from playwright.sync_api import expect, sync_playwright


def field(page, pointer):
    return page.locator("#form-fixture [data-path='" + json.dumps(pointer, separators=(',', ':')) + "']")


def run():
    with tempfile.TemporaryDirectory() as temporary:
        environment = dict(os.environ, DESIGNER_DATABASE=temporary + '/designer.sqlite3', DESIGNER_EXPORTS=temporary + '/exports')
        server = subprocess.Popen([sys.executable, '-m', 'uvicorn', 'tools.game_data_designer.app:create_app', '--factory',
                                   '--host', '127.0.0.1', '--port', '8768'], env=environment,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        try:
            for attempt in range(100):
                try:
                    with urlopen('http://127.0.0.1:8768/health') as response:
                        if response.status == 200:
                            break
                except OSError:
                    if server.poll() is not None:
                        raise RuntimeError(server.stderr.read().decode())
                    time.sleep(.1)
            else:
                raise RuntimeError('Test server did not start')
            with sync_playwright() as playwright:
                browser = playwright.chromium.launch(args=['--no-sandbox'])
                page = browser.new_page(viewport={'width': 1400, 'height': 1000})
                errors = []
                page.on('pageerror', lambda error: errors.append(str(error)))
                try:
                    page.goto('http://127.0.0.1:8768/')
                    expect(page.locator('#entity-select')).to_be_enabled()
                    page.evaluate("""async () => {
                        window.forms = await import('/static/forms.js');
                        window.snapshot = await (await fetch('/designer/snapshot')).json();
                        const fixture = document.createElement('div');
                        fixture.id = 'form-fixture';
                        Object.assign(fixture.style, {position:'fixed',inset:'0',zIndex:'9999',overflow:'auto',padding:'30px',background:'#111923'});
                        document.body.append(fixture);
                        window.renderFixture = options => {
                            window.fixtureForm?.destroy();
                            window.fixtureForm = forms.createForm(fixture, options);
                        };
                    }""")
                    result = page.evaluate("""() => {
                        let recordCount = 0;
                        let leafCount = 0;
                        const failures = [];
                        for (const record of snapshot.records) {
                            const document = snapshot.documents.find(item => item.path === record.document);
                            const schema = forms.schemaAtPointer(document.schema, record.pointer);
                            renderFixture({schema,rootSchema:document.schema,value:record.value,pathPrefix:record.pointer});
                            if (JSON.stringify(fixtureForm.getValue()) !== JSON.stringify(record.value)) failures.push(`${record.key}: value changed`);
                            if (!fixtureForm.validate().valid) failures.push(`${record.key}: invalid initial form`);
                            const controls = new Map([...window.document.querySelectorAll('#form-fixture [data-path]')].map(control => [control.dataset.path,control]));
                            const visit = (value,path) => {
                                if (value === null) return;
                                if (Array.isArray(value)) { value.forEach((entry,index) => visit(entry,path.concat(index))); return; }
                                if (typeof value === 'object') { for (const [key,entry] of Object.entries(value)) visit(entry,path.concat(key)); return; }
                                leafCount++;
                                const control = controls.get(JSON.stringify(record.pointer.concat(path)));
                                if (!control) { failures.push(`${record.key}: missing ${path.join('/')}`); return; }
                                if (typeof value === 'number' && !control.readOnly && control.tagName !== 'SELECT' && control.type !== 'number') failures.push(`${record.key}: numeric input missing`);
                                if (typeof value === 'boolean' && !control.readOnly && control.tagName !== 'SELECT') failures.push(`${record.key}: boolean selector missing`);
                            };
                            visit(record.value,[]);
                            recordCount++;
                        }
                        return {recordCount,leafCount,failures};
                    }""")
                    assert not result['failures'], result['failures'][:30]

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='ship_definitions.yml');
                        const value=structuredClone(document.value.Ships[1]);
                        delete value.ColliderPoints;
                        renderFixture({schema:forms.schemaAtPointer(document.schema,['Ships',0]),rootSchema:document.schema,value,pathPrefix:['Ships',0]});
                    }""")
                    expect(field(page, ['Ships', 0, 'ColliderType'])).to_have_value('1')
                    assert page.evaluate('fixtureForm.validate().valid')
                    field(page, ['Ships', 0, 'ColliderType']).select_option(label='provided')
                    expect(page.locator('#form-fixture').get_by_text('ColliderPoints', exact=False).first).to_be_visible()
                    assert not page.evaluate('fixtureForm.validate().valid')
                    page.locator('#form-fixture').get_by_role('button', name='Set list', exact=True).click()
                    expect(field(page, ['Ships', 0, 'ColliderPoints', 0, 0])).to_be_visible()
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='effect_definitions.yml');
                        const schema=forms.schemaAtPointer(document.schema,['EffectDefinitions',0]);
                        renderFixture({schema,rootSchema:document.schema,value:forms.defaultValue(schema,document.schema),pathPrefix:['EffectDefinitions',0]});
                    }""")
                    page.locator('#form-fixture .schema-variant').first.select_option(label='Kind: RestoreResource')
                    expect(field(page, ['EffectDefinitions', 0, 'StatId'])).to_be_visible()
                    expect(field(page, ['EffectDefinitions', 0, 'Health'])).to_have_count(0)
                    page.locator('#form-fixture .schema-variant').nth(1).select_option(label='Kind: FractionOfMaximum')
                    field(page, ['EffectDefinitions', 0, 'Id']).fill('form_test_effect')
                    field(page, ['EffectDefinitions', 0, 'DisplayName']).fill('Form test')
                    field(page, ['EffectDefinitions', 0, 'Description']).fill('Schema variant test')
                    field(page, ['EffectDefinitions', 0, 'StatId']).fill('health')
                    field(page, ['EffectDefinitions', 0, 'Amount', 'Value']).fill('2')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    field(page, ['EffectDefinitions', 0, 'Amount', 'Value']).fill('0.5')
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='items/engine.yml');
                        const value=structuredClone(document.value.Items[0]);
                        delete value.Icon;
                        window.relationValues=[{value:'engine',label:'Engine'},{value:'hull',label:'Hull'}];
                        renderFixture({schema:forms.schemaAtPointer(document.schema,['Items',0]),rootSchema:document.schema,value,pathPrefix:['Items',0],
                            relationOptions:path=>path.at(-1)==='CategoryId'?relationValues:null});
                    }""")
                    expect(field(page, ['Items', 0, 'CategoryId'])).to_have_value('engine')
                    assert field(page, ['Items', 0, 'CategoryId']).get_attribute('readonly') is not None
                    page.locator('#form-fixture select[aria-label="Optional field"]').last.select_option('Icon')
                    page.locator('#form-fixture').get_by_role('button', name='Add field', exact=True).last.click()
                    expect(field(page, ['Items', 0, 'Icon'])).to_be_visible()
                    assert not page.evaluate('fixtureForm.validate().valid')
                    page.locator('#form-fixture .schema-null-toggle input').check()
                    assert page.evaluate('fixtureForm.getValue().Icon === null')
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const schema={type:'object',required:['Target'],properties:{Target:{type:'string',enum:['a','b']}}};
                        window.relationValues=[{value:'a',label:'Alpha'},{value:'x',label:'Rejected by enum'}];
                        renderFixture({schema,value:{Target:'a'},relationOptions:path=>path[0]==='Target'?relationValues:null});
                    }""")
                    expect(field(page, ['Target']).locator('option')).to_have_count(2)
                    expect(field(page, ['Target']).locator('option', has_text='Rejected')).to_have_count(0)
                    page.evaluate("""() => {
                        relationValues.push({value:'b',label:'Beta'});
                        fixtureForm.setValue(fixtureForm.getValue());
                    }""")
                    field(page, ['Target']).select_option(label='Beta')
                    assert page.evaluate('fixtureForm.getValue().Target') == 'b'
                    assert page.evaluate('fixtureForm.validate().valid')
                    assert not errors, errors
                    print(f"PASS: {result['recordCount']} real record forms, {result['leafCount']} visible scalar values, conditional fields, variants, nullable optional fields, constrained and refreshed relations")
                finally:
                    browser.close()
        finally:
            server.terminate()
            server.wait(timeout=10)


if __name__ == '__main__':
    run()
