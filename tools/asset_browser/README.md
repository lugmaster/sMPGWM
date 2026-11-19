# Local icon picker

Open **index.html** in your browser. No server, npm packages, or internet connection
is needed. The tool reads the two atlas images directly from
`sMPGWM.Game/assets/ui/icons/atlases`; keep it in `tools/asset_browser`.

To refresh the catalog and open the picker, run from the repository root:

```powershell
python tools/asset_browser/open_browser.py
```

## Choosing an icon

- Each atlas has its own tab: `icons_1.png` (`IconsOne`) and `icons_2.png` (`IconsTwo`).
- Search by name, group, or exact numeric index (`42` or `#42`). Multiple words
  narrow the results. Use the group dropdown to browse a category or author.
- Click an icon to copy its full C# reference, such as
  `IconsTwo.Andymeneely.PoliceBadge`, and inspect a larger preview.
- The selection panel also copies the index or the YAML lookup key, which matches
  the C# reference: `IconsOne.Group.Name` or `IconsTwo.Group.Name`.
  Use these keys in YAML `Icon` fields or with `IconReferences.Get` /
  `IconReferences.GetReference`. Indices are local to each icon set, not shared
  between sets.
- Adjust preview zoom or background to inspect small or white icons. The first
  atlas uses nearest-neighbor enlargement for its pixel art.
- If your browser blocks clipboard access from local files, select the displayed
  value and press Ctrl+C (Cmd+C on macOS).

Use the numbered pages or First / Previous / Next / Last controls to navigate.
The current page is highlighted; ellipses mark skipped pages. Choose 60, 120
(default), or 240 icons per page, or All to show every matching icon in the
selected atlas. Changing the page size keeps the first visible
icon on the resulting page. Search and atlas changes return to page 1.
Search covers the entire selected atlas, not just the current page.
The tool does not edit game files. Effects are not included.

## Updating the catalog

The checked-in `catalog.js` lets the page work immediately via `file://` without
fetching JSON or starting a server. After changing the C# definitions or
regenerating the atlases, rebuild it with Python 3 (standard library only):

```powershell
python tools/asset_browser/build_catalog.py
```

Then reload the page. This parses `IconsOne.cs` and `IconsTwo.cs` to obtain the
actual names, indices, texture paths, and atlas regions. It does not need the
original downloaded PNG collection. Unsupported definition layouts or invalid
regions fail explicitly rather than producing incorrect icon references.
