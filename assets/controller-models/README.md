# 3D controller models

Each ZIP contains a `model.json` definition and its OBJ meshes directly at the archive root. Handheld Companion setup downloads selected models from this folder.

## Install manually

Download a ZIP, create `%LOCALAPPDATA%\HandheldCompanion\3DModels\<model-name>`, and extract the ZIP there. Open the overlay model dropdown to refresh the list, select the model, and hide/show the overlay after edits.

## Contribute a model

1. Create and test your `model.json` and referenced OBJ files in Handheld Companion. An existing ZIP can be used as a starting point; give your model a unique `Id` and `Name`.
2. ZIP the files without an enclosing directory. Include any required attribution in your contribution.
3. Submit the ZIP to this folder through a pull request. Update `manifest.json` with the model's folder name (`Model`), ZIP filename (`File`), archive SHA-256 (`Sha256`), and total extracted byte size (`Size`). These are archive metadata, not fields in `model.json`.

Maintainers add the model's download entry and checkbox to the installer. Adding a ZIP here does not change installers already distributed. Keep existing ZIPs unchanged for those installers; use a new filename when updating a published model.

Download URL pattern:

```text
https://raw.githubusercontent.com/Valkirie/HandheldCompanion/main/assets/controller-models/<filename>.zip
```