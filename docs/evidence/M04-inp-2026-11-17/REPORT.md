# Tolerant flat INP import — 2026-11-17

Implemented supported global volume-mesh extraction from flat CalculiX/Abaqus
decks with an explicit skipped-feature report. See [behavior and limits](../../WEB_INP_IMPORT.md).

Validation: 3,502 portable characterization checks across en-US/it-IT; real HTTP
workflow; five browser workflows, including full cube-deck import and report;
web and client production builds. Existing supported-data corruption tests remain.
Two previous trial rejection cases (material block and node-surface block) now
assert successful mesh import with an explicit warning, per the user's request.
No original root Prepomac tests were changed.

Analysis definitions are skipped and defaults regenerated. Scoped assemblies are
not flattened. No desktop differential was run, and full INP/Prepomac parity and
M04 completion are not claimed. Includes still require local companion files.
