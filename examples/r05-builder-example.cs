// For the complete six-page reference, see r05-full-reference-builder.cs and r05-reference/README.md.
using System;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using EplanEngineering.Runtime;

public static class R05BuilderExample
{
    public static void Build(Project project, string args)
    {
        const string prefix = "=LINE01+c01";
        const string returnStrip = prefix + "-205XT1";
        const string feedStrip = prefix + "-205XT2";
        var page = EplanSchematicDsl.CreatePage(project, "LINE01", "c01", "205",
            "Auxiliary three-valve service manifold", frame: String.IsNullOrWhiteSpace(args) ? "FN1_002" : args);
        var cores = new EplanApiToolkit.CableCoreMap();
        EplanSchematicDsl.AddTerminalStrip(page, feedStrip, new PointD(48, 168), "Manifold feed terminals");
        EplanSchematicDsl.AddTerminalStrip(page, returnStrip, new PointD(48, 60), "Manifold return terminals");

        for (int lane = 1; lane <= 3; lane++)
        {
            double x = 72 + (lane - 1) * 64;
            string valve = prefix + "-205YV" + lane;
            EplanSchematicDsl.AddTerminal(page, feedStrip, lane.ToString(), new PointD(x, 168));
            var solenoid = EplanSchematicDsl.AddSolenoidValve(page, valve, new PointD(x, 110),
                "Service valve " + lane, "SMC.SY3120-5LZ-M5");
            solenoid.Properties.FUNC_CONNECTIONDESIGNATION[1] = "+";
            solenoid.Properties.FUNC_CONNECTIONDESIGNATION[2] = "-";
            EplanSchematicDsl.AddTerminal(page, returnStrip, lane.ToString(), new PointD(x, 60));
            EplanApiToolkit.ValveCable(project, page, prefix + "-205W" + lane, x, 144, 80,
                "2 x 0.5 mm² control cable", 3, 2, cores);
        }
    }
}
