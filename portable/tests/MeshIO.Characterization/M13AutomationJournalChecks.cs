using Mustelem.Application;

internal static class M13AutomationJournalChecks
{
    public static void Run(Action<bool, string> check)
    {
        // 1. Unattended batch exit status codes (M13-T02)
        check(AutomationExitCodes.StatusName(AutomationExitCodes.Ok) == "Ok", "M13 exit code 0 -> Ok");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.InvalidArguments) == "InvalidArguments", "M13 exit code 1 -> InvalidArguments");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.RegenerationFailed) == "RegenerationFailed", "M13 exit code 2 -> RegenerationFailed");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.ScriptError) == "ScriptError", "M13 exit code 3 -> ScriptError");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.TimedOut) == "TimedOut", "M13 exit code 4 -> TimedOut");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.PromptRefused) == "PromptRefused", "M13 exit code 5 -> PromptRefused");
        check(AutomationExitCodes.StatusName(AutomationExitCodes.Cancelled) == "Cancelled", "M13 exit code 7 -> Cancelled");

        // 2. Canonical Python enum vocabulary & API catalog (M13-T01)
        var catalog = PythonEnumVocabularyRegistry.Describe();
        check(catalog.EnumVocabulary.Length >= 20, "M13 enum vocabulary exposes >=20 canonical enums");
        check(catalog.Methods.Length >= 40, "M13 API catalog describes >=40 public pmx methods");
        check(PythonEnumVocabularyRegistry.ValidateEnumValue("model_space", "threed") == "ThreeD", "M13 enum validator normalizes case");
        check(PythonEnumVocabularyRegistry.ValidateEnumValue("unit_system", "MM_TON_S_C") == "MM_TON_S_C", "M13 accepts valid unit system");
        check(PythonEnumVocabularyRegistry.ValidateEnumValue("view", "results") == "results", "M13 accepts lowercase selection view");

        bool refusedUndefined = false;
        try { PythonEnumVocabularyRegistry.ValidateEnumValue("model_space", "Undefined"); }
        catch (ArgumentException) { refusedUndefined = true; }
        check(refusedUndefined, "M13 refuses 'Undefined' model_space");

        bool refusedFatlabRuntime = false;
        try { PythonEnumVocabularyRegistry.ValidateEnumValue("fatigue_backend", "FATLAB Runtime"); }
        catch (ArgumentException) { refusedFatlabRuntime = true; }
        check(refusedFatlabRuntime, "M13 refuses retired 'FATLAB Runtime' in enum vocabulary");

        // 3. Durable command journal, Undo/Redo branch synchronization, recorded-script isolation & restart durability (M13-T02)
        string root = Path.Combine(Path.GetTempPath(), "mustelem-m13-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var journal = new DurableProjectJournalStore(root);
            journal.Record("ui", "edit", "Add material Steel", 1, 2, "pmx.model.materials.add('Steel', [pmx.create.elastic(210000, 0.3)])");
            journal.Record("python", "edit", "Add parameter Load", 2, 3, "pmx.model.parameters.add('Load', '1000')");
            journal.Record("mcp", "script", "Recorded script", 3, 5, "selection_1 = [1, 2]\npmx.model.node_sets.add('NS1', selection_1)", isRecordedScript: true);

            var snap1 = journal.Snapshot(5, "Bracket");
            check(snap1.ActiveCount == 3 && snap1.UndoneCount == 0, "M13 journal records 3 active entries across UI/Python/MCP");
            check(snap1.PythonScript.Contains("def _recorded_script_1():", StringComparison.Ordinal), "M13 recorded script isolates locals inside helper function");

            // Undo hides tip entry from active count and generated Python script
            journal.SyncUndoRedo(isRedo: false, currentRevision: 3);
            var snapUndo = journal.Snapshot(3, "Bracket");
            check(snapUndo.ActiveCount == 2 && snapUndo.UndoneCount == 1, "M13 Undo moves tip entry to undone branch");
            check(!snapUndo.PythonScript.Contains("_recorded_script_1", StringComparison.Ordinal), "M13 undone command excluded from generated Python journal");

            // Redo restores it
            journal.SyncUndoRedo(isRedo: true, currentRevision: 5);
            var snapRedo = journal.Snapshot(5, "Bracket");
            check(snapRedo.ActiveCount == 3 && snapRedo.UndoneCount == 0, "M13 Redo restores undone entry");

            // Undo then commit new partial-failure script -> prunes undone branch permanently
            journal.SyncUndoRedo(isRedo: false, currentRevision: 3);
            journal.Record("python", "script", "Partial script", 3, 4, "pmx.model.parameters.add('P2', '5')\nraise RuntimeError('stop')",
                isRecordedScript: true, partialFailure: true, partialFailureError: "stop");
            var snapBranch = journal.Snapshot(4, "Bracket");
            check(snapBranch.ActiveCount == 3 && snapBranch.UndoneCount == 0, "M13 new commit after Undo prunes old undone branch");
            check(snapBranch.PythonScript.Contains("except (Exception, SystemExit):", StringComparison.Ordinal),
                "M13 partial-failure recorded script wraps replay in try/except");

            // Restart durability
            var reopened = new DurableProjectJournalStore(root);
            var snapRestart = reopened.Snapshot(4, "Bracket");
            check(snapRestart.ActiveCount == 3 && snapRestart.PythonScript == snapBranch.PythonScript,
                "M13 durable command journal survives restart identically");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
