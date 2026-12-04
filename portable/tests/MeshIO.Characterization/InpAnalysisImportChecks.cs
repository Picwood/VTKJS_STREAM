using CaeModel;
using Mustelem.Application;
using Mustelem.Persistence;
using System.Text;

internal static class InpAnalysisImportChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("inp-analysis-").FullName;
        const string mesh = "*NODE\n1,0,0,0\n2,1,0,0\n3,0,1,0\n4,0,0,1\n*ELEMENT,TYPE=C3D4,ELSET=Body\n1,1,2,3,4\n";
        const string data = "*SOLID SECTION, MATERIAL=Steel, ELSET=body\n,\n*MATERIAL,NAME=Steel\n*DENSITY\n7.85D-9,20\n7.7e-9,100\n*ELASTIC\n210000,.3,20\n200000,.29,100\n";
        try
        {
            string source = Path.Combine(root, "source.inp");
            string Import(string input, out string[] report)
            {
                File.WriteAllText(source, input);
                string target = Path.Combine(root, Guid.NewGuid() + ".pma");
                report = ProjectMeshImport.ImportWithReport(source, target, 1000, 0);
                return target;
            }
            string result = Import(mesh + data, out var warnings);
            var project = StaticProjectArchive.Open(result); var model = project.Model;
            check(warnings.Length == 0 && model.Materials.Count == 1 && model.Sections.Count == 1, "supported material/section declarations suppress fallback definitions and skip notices");
            var material = model.Materials["Steel"];
            var elastic = material.Properties.OfType<Elastic>().Single().YoungsPoissonsTemp;
            var density = material.Properties.OfType<Density>().Single().DensityTemp;
            check(material.TemperatureDependent && elastic.Length == 2 && elastic[1][0].Value == 200000 && elastic[1][2].Value == 100 &&
                density[0][0].Value == 7.85e-9 && material.Properties[0] is Density && material.Properties[1] is Elastic,
                "INP import preserves temperature tables, Fortran exponents and property order");
            check(model.Sections.Values.Single().MaterialName == "Steel" && model.Sections.Values.Single().RegionName == "Body" &&
                ProjectService.Inspect(result).SectionAssignments!.UnassignedElements == 0, "forward references resolve to canonical imported material and element-set names");
            string deck = Encoding.UTF8.GetString(AnalysisArchive.Open(result).Input);
            check(deck.Contains("210000") && deck.Contains("200000") && deck.Contains("Steel") && !model.Materials.ContainsKey("ELASTIC"),
                "export uses imported properties and assignments instead of entered fallback values");
            string reopened = Path.Combine(root, "resaved.pma"); StaticProjectArchive.Save(reopened, project);
            check(StaticProjectArchive.Open(reopened).MaterialIdentities.SequenceEqual(project.MaterialIdentities) &&
                StaticProjectArchive.Open(reopened).SectionIdentities.SequenceEqual(project.SectionIdentities), "imported material and section identities persist across resave");
            string scopedDefinitions = "*PART,NAME=Ignored\n" + mesh + data.Replace("*DENSITY", "*DENSITY,X=1,X=2") + "*END PART\n";
            string scopedResult = Import(scopedDefinitions + mesh + data, out warnings);
            check(StaticProjectArchive.Open(scopedResult).Model.Materials.Count == 1 && warnings.Any(item => item.Contains("*PART")),
                "analysis parsing skips unsupported scopes without interpreting malformed scoped property data");
            string skipped = Import(mesh + data.Replace("*ELASTIC", "*ELASTIC,TYPE=ENGINEERING CONSTANTS"), out warnings);
            var unsupported = StaticProjectArchive.Open(skipped).Model;
            check(unsupported.Materials.Count == 0 && unsupported.Sections.Count == 0 && !ProjectService.Inspect(skipped).CanSolve &&
                warnings.Any(item => item.Contains("TYPE=")) && warnings.Any(item => item.Contains("unassigned")), "unsupported elasticity skips dependent sections and never substitutes fallback assignments");
            string partial = Import(mesh + data.Replace("*SOLID SECTION, MATERIAL=Steel, ELSET=body", "*SOLID SECTION, MATERIAL=Steel, ELSET=body, ORIENTATION=Local"), out warnings);
            check(StaticProjectArchive.Open(partial).Model.Sections.Count == 0 && warnings.Any(item => item.Contains("ORIENTATION")),
                "unsupported section options skip the entire assignment without creating defaults");
            string collision = Import(mesh + "*MATERIAL,NAME=ELASTIC\n*ELASTIC,TYPE=ISOTROPIC\n1234,.22\n", out warnings);
            check(StaticProjectArchive.Open(collision).Model.Materials["ELASTIC"].Properties.OfType<Elastic>().Single().YoungsPoissonsTemp[0][0].Value == 1234 &&
                StaticProjectArchive.Open(collision).Model.Sections.Values.Single().MaterialName == "ELASTIC-1" && warnings.Any(item => item.Contains("default")),
                "mesh defaults use a distinct material and never overwrite an unassigned imported ELASTIC material");
            string subset = Import(mesh + data + "*PLASTIC\n100,0\n*STATIC\n", out warnings);
            check(StaticProjectArchive.Open(subset).Model.Materials["Steel"].Properties.Count == 2 && warnings.Any(item => item.Contains("*PLASTIC")),
                "unsupported properties are reported while supported material tables remain intact");
            foreach (string invalid in new[] {
                data.Replace("210000,.3,20", "NaN,.3,20"), data.Replace("210000,.3,20", "-1,.3,20"),
                data.Replace("210000,.3,20", "210000,.5,20"), data.Replace("7.85D-9,20", "0,20"),
                data + "*MATERIAL,NAME=steel\n*ELASTIC\n1000,.3\n", data + "*DENSITY\n1\n",
                data.Replace("*MATERIAL,NAME=Steel", "*MATERIAL"), data.Replace("*DENSITY", "*DENSITY,DEPENDENCIES=0,DEPENDENCIES=1") })
            {
                File.WriteAllText(source, mesh + invalid);
                string target = Path.Combine(root, Guid.NewGuid() + ".pma");
                bool failed = false;
                try { ProjectMeshImport.ImportWithReport(source, target, 1000, 0); } catch (InvalidDataException) { failed = true; }
                check(failed && !File.Exists(target) && File.ReadAllText(source) == mesh + invalid, "malformed supported material input rejects atomically and preserves the source");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
