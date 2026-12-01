"""Build the x64 .NET Framework EPLAN 2027 library merge host."""
from __future__ import annotations

import argparse
import os
from pathlib import Path
import shutil
import subprocess


ROOT = Path(__file__).resolve().parent


def build(platform: Path, output: Path, compiler: Path, framework: Path | None = None):
    platform, output, compiler = platform.resolve(strict=True), output.resolve(), compiler.resolve(strict=True)
    output.mkdir(parents=True, exist_ok=True)
    deterministic = compiler.suffix.lower() == ".dll"
    if deterministic:
        prefix = ["dotnet", str(compiler)]
        framework = (framework or Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319").resolve(strict=True)
        flags = ["/noconfig", "/nostdlib+", "/deterministic", f"/pathmap:{ROOT}=/_/dataportal-bridge/native"]
        reference_names = ("mscorlib", "System", "System.Core", "System.Xml", "System.Xml.Linq")
        common = [framework / (name + ".dll") for name in reference_names]
    else:
        prefix = [str(compiler)]
        flags = []
        common = ["System.Xml.Linq.dll", "System.Core.dll"]

    def api(name):
        return platform / f"Eplan.EplApi.{name}u.dll"

    def compile_one(name, suffix, references):
        target = "exe" if suffix == ".exe" else "library"
        command = prefix + flags + [
            "/nologo", "/debug-", "/optimize+", "/codepage:65001", "/langversion:5",
            "/target:" + target, "/platform:x64", "/out:" + str(output / (name + suffix)),
        ]
        command.extend("/reference:" + str(path) for path in references)
        subprocess.run(command + [str(ROOT / (name + ".cs"))], check=True)

    data = common + [api("MasterData"), api("Base")]
    compile_one("ProductionMergeWorker", ".dll", data + [api("System"), api("AF")])
    worker = output / "ProductionMergeWorker.dll"
    compile_one("MergeOperations", ".dll", data + [worker])
    compile_one("BackupActionOperations", ".dll", data + [worker, api("AF")])
    compile_one("NativeLauncher", ".exe", common + [api("Starter")])
    shutil.copyfile(ROOT / "NativeLauncher.exe.config", output / "NativeLauncher.exe.config")
    print("Built five repository-owned native merge files.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--platform-bin", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--csc", type=Path)
    parser.add_argument("--framework-ref", type=Path, help="Reference directory for a Roslyn build.")
    args = parser.parse_args()
    compiler = args.csc or Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    build(args.platform_bin, args.output, compiler, args.framework_ref)


if __name__ == "__main__":
    main()
