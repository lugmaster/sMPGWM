# Universe presets

The browser editor saves named configuration files in this folder. Enter a name
and click **Save preset**, then use the preset selector and **Load preset** to
restore those settings later.

Each `.json` contains the full configuration and can also be used with the CLI:

```powershell
python .\tools\universe_poc\generate.py --config "presets/My experiment.json"
```

Saving and loading do not generate images or overwrite `config.json`. Presets can
contain experiments that fail generation validation, such as mismatched placement
band counts. Generation still applies all existing validation rules and records
rejected inputs in `runs/_web_requests/`.

Names allow 1–80 letters, numbers, spaces, underscores, and hyphens, starting with a
letter or number. Windows reserved filenames are not allowed. Existing presets
are preserved: use a different name to save a new version.

Only settings compatible with the current `config.json` structure and its
read-only text settings can be loaded. JSON files are ordinary editable files;
this folder is not Git-ignored, so presets can be shared through version control.
