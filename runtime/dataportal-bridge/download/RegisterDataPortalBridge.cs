using System;
using System.IO;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Scripting;

public class RegisterDataPortalBridge
{
    [Start]
    public void Run()
    {
        string directory = Environment.GetEnvironmentVariable("EPLAN_ENGINEERING_RUNTIME_BIN");
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("Set EPLAN_ENGINEERING_RUNTIME_BIN to the setup output directory before starting EPLAN.");
        string module = Path.Combine(Path.GetFullPath(directory), "EplanEngineering.DataPortalBridge.dll");
        if (!File.Exists(module))
            throw new FileNotFoundException("Run setup before registering the add-in.", module);
        var context = new ActionCallingContext();
        context.AddParameter("register", module);
        if (!new CommandLineInterpreter().Execute("EplApiModuleActionNet", context))
            throw new InvalidOperationException("EPLAN could not register the Data Portal add-in.");
    }
}
