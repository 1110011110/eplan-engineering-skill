using System;
using System.IO;
using System.Xml.Linq;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Specialized;
using Eplan.EplApi.System;
using Eplan.EplApi.MasterData;
public class ProductionMergeWorker {
 public static string ValidateMapping() {
  const string scheme="InternalRefDefScheme",prefix="USER.PartsManagementGui.FieldMapping.InternalRefDefScheme.";
  var settings=new Eplan.EplApi.Base.Settings();
  if(!settings.GetBoolSetting(prefix+"ReadOnly",0)||settings.GetBoolSetting(prefix+"Data.FieldSafe.FunctionTemplate",0)||settings.GetBoolSetting(prefix+"Data.FieldSafe.Accessory",0)||!String.IsNullOrEmpty(settings.GetStringSetting(prefix+"Data.FieldSafe.Properties",0))||!String.IsNullOrEmpty(settings.GetStringSetting(prefix+"Data.ConfPropertySafe.IdentNames",0)))throw new InvalidOperationException("Identity field mapping scheme is not safe");
  foreach(string block in new string[]{"Attribute","FreeProperties"})foreach(string side in new string[]{"SourceId","TargetId"}) {
   string path=prefix+"Data."+block+"."+side;
   for(uint i=0;i<settings.GetCountOfValues(path);i++)if(settings.GetNumericSetting(path,(int)i)!=0)throw new InvalidOperationException("Identity mapping contains field remapping");
  }
  return scheme;
 }
 static readonly HashSet<string> Volatile=new HashSet<string>(new string[]{
  "P_PART_CREATE","P_PART_LASTCHANGE","P_PART_CREATE_DATE_UTC","P_PART_LASTCHANGE_DATE_UTC",
  "P_PART_ADDRESS_CREATE","P_PART_ADDRESS_LASTCHANGE","P_PART_TERMINAL_CREATE","P_PART_TERMINAL_LASTCHANGE",
  "P_PART_ACCESSORYLIST_CREATE","P_PART_ACCESSORYLIST_LASTCHANGE","P_PART_ACCESSORYPLACEMENT_CREATE","P_PART_ACCESSORYPLACEMENT_LASTCHANGE",
  "P_PART_CONSTRUCTION_CREATE","P_PART_CONSTRUCTION_LASTCHANGE","lastchange"},StringComparer.Ordinal);
 public static string HashFile(string file) {using(var s=File.OpenRead(file))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
 static XElement Canonical(XElement element) {
  var result=new XElement(element.Name);
  foreach(var a in element.Attributes().Where(a=>!Volatile.Contains(a.Name.LocalName)).OrderBy(a=>a.Name.ToString(),StringComparer.Ordinal))result.Add(new XAttribute(a));
  foreach(var node in element.Nodes()) {var child=node as XElement;if(child!=null)result.Add(Canonical(child));else if(node is XText&&!String.IsNullOrWhiteSpace(((XText)node).Value))result.Add(new XText(((XText)node).Value));}
  return result;
 }
 public static string EntityHash(XElement entity) {using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Canonical(entity).ToString(SaveOptions.DisableFormatting)))).Replace("-","").ToLowerInvariant();}
 static string NameOf(XElement entity) {
  foreach(string name in new string[]{"P_PART_TERMINAL_NAME","P_PART_ACCESSORYLIST_NAME","P_PART_ACCESSORYPLACEMENT_NAME","P_PART_ADDRESS_SHORTNAME","P_PART_CONSTRUCTION_NAME","identname"})if(entity.Attribute(name)!=null)return (string)entity.Attribute(name);
  throw new InvalidDataException("Unsupported named entity type "+entity.Name.LocalName);
 }
 public static XElement Snapshot(string export,string database) {
  var root=XDocument.Load(export).Root;var snapshot=new XElement("snapshot",new XAttribute("database",database),new XAttribute("hashAlgorithm","SHA256-canonical-v1"),new XAttribute("exportSha256",HashFile(export)));
  snapshot.Add(new XElement("excludedAuditAttributes",Volatile.OrderBy(v=>v,StringComparer.Ordinal).Select(v=>new XElement("attribute",v))));
  foreach(var data in root.Elements()) {
   if(data.Name.LocalName=="part") {
    var variants=data.Elements("variant").ToList();if(variants.Count==0)throw new InvalidDataException("Part has no exported variant");
    foreach(var variant in variants) {
     var single=new XElement(data);single.Elements("variant").Remove();single.Add(new XElement(variant));
     snapshot.Add(new XElement("entity",new XAttribute("kind","part"),new XAttribute("number",(string)data.Attribute("P_ARTICLE_PARTNR")),new XAttribute("variant",(string)variant.Attribute("P_ARTICLE_VARIANT")),new XAttribute("hash",EntityHash(single)),new XElement("data",single)));
    }
   } else {
    snapshot.Add(new XElement("entity",new XAttribute("kind",data.Name.LocalName),new XAttribute("name",NameOf(data)),new XAttribute("class",(string)data.Attribute("class")??""),new XAttribute("hash",EntityHash(data)),new XElement("data",new XElement(data))));
   }
  }
  return snapshot;
 }

 public static int Run(string bin,string folder) {
  folder=Path.GetFullPath(folder);var report=new XElement("nativeMergeResult",new XAttribute("success",false),new XAttribute("pid",System.Diagnostics.Process.GetCurrentProcess().Id));
  EplApplication app=null;MDPartsDatabase db=null;bool initialized=false;string stage="readPlan";
  try {
   var plan=XDocument.Load(Path.Combine(folder,"native-plan.xml")).Root;
   string operation=(string)plan.Attribute("operation");
   if(operation!="configuration"&&operation!="snapshot"&&operation!="stage"&&operation!="snapshot-and-stage"&&operation!="pathmap"&&operation!="apply"&&operation!="recover"&&operation!="backupActionTest"&&operation!="backup-clone"&&operation!="upgrade-scratch")
    throw new InvalidOperationException("Unsupported native operation");
   string database=operation=="configuration"?null:Path.GetFullPath((string)plan.Attribute("database"));
   report.SetAttributeValue("operation",operation);
   if(database!=null)report.Add(new XElement("database",database));
   string stageDatabase = operation == "snapshot-and-stage" ? GetIsolatedStagePath(folder) : database;
   if(operation=="stage" || operation=="snapshot-and-stage")
    ValidateStage(folder,stageDatabase,plan);
   if(operation!="stage"&&database!=null&&!File.Exists(database))throw new FileNotFoundException("Explicit target database missing");
   stage="initializeElectricP8";app=new EplApplication();app.EplanBinFolder=bin;app.QuietMode=EplApplication.QuietModes.ShowNoDialogs;app.Init("Basic",false,false);initialized=true;
   string selected=MDPartsManagement.SelectedPartsDatabaseAsString;report.Add(new XElement("selectedDatabaseAtStart",selected));
   var paths=new XElement("pathMap");foreach(string variable in new string[]{"MD_MACROS","MD_IMG","MD_DOCUMENTS","MD_PARTS"})paths.Add(new XElement("path",new XAttribute("variable",variable),new XAttribute("value",Eplan.EplApi.Base.PathMap.SubstitutePath("$("+variable+")"))));report.Add(paths);
   if(!String.IsNullOrEmpty(selected)&&selected.EndsWith(".alk",StringComparison.OrdinalIgnoreCase))
    report.Add(new XElement("selectedDatabaseResolved",Eplan.EplApi.Base.PathMap.SubstitutePath(selected)));
   if(operation=="configuration"||operation=="pathmap"){report.Add(new XElement("selectedDatabaseAtEnd",MDPartsManagement.SelectedPartsDatabaseAsString));report.SetAttributeValue("success",true);return 0;}
   if(operation=="upgrade-scratch") {
    stage="validateScratchCopy";
    ValidateScratchCopy(folder,database,Eplan.EplApi.Base.PathMap.SubstitutePath("$(MD_PARTS)"));
   }
   stage="openExplicitDatabase";var manager=new MDPartsManagement();if(operation=="stage")manager.CreateDatabase(database);db=manager.OpenDatabase(database);
   if(operation=="upgrade-scratch") {
    stage="upgradeScratchSchema";
    if(db.IsSchemeUpToDate||!String.Equals(Convert.ToString(db.Version),"4.0",StringComparison.Ordinal))
     throw new InvalidOperationException("Upgrade requires an old 4.0 scratch copy");
    report.Add(new XElement("scratchSchemaBefore",db.Version));
    db.UpdateScheme();
    db.Close();db=null;
    db=manager.OpenDatabase(database);
    if(!db.IsSchemeUpToDate||db.IsReadOnly)throw new InvalidOperationException("Reopened scratch schema is not writable and current");
   }
   var databaseState=new XElement("databaseState",new XAttribute("isReadOnly",db.IsReadOnly),new XAttribute("schemeUpToDate",db.IsSchemeUpToDate),new XAttribute("version",db.Version));
   report.Add(databaseState);
   if((operation=="stage"||operation=="apply"||operation=="recover")&&(db.IsReadOnly||!db.IsSchemeUpToDate))
    throw new InvalidOperationException("The explicit target database must be writable and have the current 2027 schema");
   if(operation=="stage") {
    stage="stageVerifiedXml";ImportStage(db, plan, report);
   }
   databaseState.SetAttributeValue("parts",db.Parts.Length);
   stage="exportAllEntityTypes";string export=Path.Combine(folder,operation=="recover"?"recover-entry-all-items.xml":"all-items.xml");db.ExportPartsDatabaseItems(export,MDPartsDatabase.DataFormat.XML,true,true,true,true,true,true);
   stage="canonicalSnapshot";var snapshot=Snapshot(export,database);new XDocument(snapshot).Save(Path.Combine(folder,operation=="recover"?"recover-entry-snapshot.xml":"snapshot.xml"));report.SetAttributeValue("entities",snapshot.Elements("entity").Count());
   if(operation=="snapshot-and-stage") {
    // The target handle is used exclusively for export and is closed before any import.
    db.Close();db=null;
    stage="createIsolatedCandidate";
    Directory.CreateDirectory(Path.GetDirectoryName(stageDatabase));
    ValidateStage(folder, stageDatabase, plan);
    manager.CreateDatabase(stageDatabase);
    db=manager.OpenDatabase(stageDatabase);
    if(db.IsReadOnly||!db.IsSchemeUpToDate)
     throw new InvalidOperationException("The isolated candidate must be writable and current");
    stage="stageVerifiedXml";ImportStage(db, plan, report);
    stage="exportStagedCandidate";
    string stagedExport=Path.Combine(folder,"staged-all-items.xml");
    db.ExportPartsDatabaseItems(stagedExport,MDPartsDatabase.DataFormat.XML,true,true,true,true,true,true);
    var stagedSnapshot=Snapshot(stagedExport,stageDatabase);
    new XDocument(stagedSnapshot).Save(Path.Combine(folder,"staged-snapshot.xml"));
    report.Add(new XElement("stagedDatabase", new XAttribute("path", stageDatabase),
     new XAttribute("entities", stagedSnapshot.Elements("entity").Count())));
   }
   if(operation=="apply"||operation=="recover") {
    stage="mergeOrRecover";db=(MDPartsDatabase)System.Reflection.Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MergeOperations.dll")).GetType("MergeOperations").GetMethod("Run").Invoke(null,new object[]{manager,db,folder,database,plan,snapshot,report});
   }
   if(operation=="backupActionTest"||operation=="backup-clone") {
    db.Close();db=null;stage="officialBackupRestore";const string helper="BackupActionOperations";db=(MDPartsDatabase)System.Reflection.Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,helper+".dll")).GetType(helper).GetMethod("Run").Invoke(null,new object[]{manager,folder,database,snapshot,report});
   }
   report.Add(new XElement("selectedDatabaseAtEnd",MDPartsManagement.SelectedPartsDatabaseAsString));
   if(selected!=MDPartsManagement.SelectedPartsDatabaseAsString)throw new InvalidOperationException("Selected database changed");
   report.SetAttributeValue("success",true);return 0;
  }catch(Exception e){while(e is System.Reflection.TargetInvocationException&&e.InnerException!=null)e=e.InnerException;var be=e as Eplan.EplApi.Base.BaseException;string text=be==null?e.Message:be.GetMessageText();report.Add(new XElement("error",new XAttribute("stage",stage),new XAttribute("type",e.GetType().FullName),new XAttribute("hresult",e.HResult),new XAttribute("code",be==null?"":be.GetMessageIndex()),new XAttribute("mentionsLicense",text.IndexOf("license",StringComparison.OrdinalIgnoreCase)>=0||text.Contains("许可")),new XAttribute("diagnostic",System.Text.RegularExpressions.Regex.Replace(text,@"[0-9]{6,}","[number]"))));return 1;}
  finally {
   if(db!=null)try{db.Close();}catch(Exception e){report.Add(new XElement("closeError",e.GetType().FullName));report.SetAttributeValue("success",false);}
   if(initialized)try{app.Exit();report.SetAttributeValue("ownHostExited",true);}catch(Exception e){report.Add(new XElement("exitError",e.GetType().FullName));report.SetAttributeValue("success",false);}
   if((string)report.Attribute("operation")=="apply"&&(string)report.Attribute("success")=="false"&&!File.Exists(Path.Combine(folder,"journal.xml")))report.SetAttributeValue("rollbackConfirmed",true);
   report.SetAttributeValue("finished",DateTimeOffset.Now);new XDocument(report).Save(Path.Combine(folder,"native-result.xml"));
  }
 }

 static string GetIsolatedStagePath(string folder) {
  string candidate = Path.Combine(folder, "candidate");
  if (Directory.Exists(candidate) || File.Exists(candidate))
   throw new InvalidOperationException("The candidate directory must be new");
  return Path.Combine(candidate, "Candidate.alk");
 }

 static void ValidateStage(string folder, string database, XElement plan) {
  if(File.Exists(database)||Directory.Exists(Path.ChangeExtension(database,"adb")))
   throw new InvalidOperationException("Staging target must be new");
  string prefix=folder.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
  if(!database.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
   throw new InvalidOperationException("Staging database must stay in job folder");
  var stageParent=new DirectoryInfo(Path.GetDirectoryName(database));
  for(var dir=stageParent;dir!=null;dir=dir.Parent)
   if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)
    throw new InvalidOperationException("Staging must use physical directories");
  foreach(var file in plan.Elements("file"))
   if(HashFile((string)file.Attribute("path"))!=(string)file.Attribute("sha256"))
    throw new InvalidDataException("Stage XML checksum mismatch");
 }

 static void ImportStage(MDPartsDatabase db, XElement plan, XElement report) {
  string mapping=ValidateMapping();report.Add(new XElement("fieldMapping",mapping));
  foreach(var file in plan.Elements("file")) {
   string path=(string)file.Attribute("path");
   if (HashFile(path)!=(string)file.Attribute("sha256"))
    throw new InvalidDataException("Stage XML checksum mismatch");
   db.ImportParts(path,"XPamImportXml",MDPartsDatabase.ImportMode.AppendNewRecords,false,MDPartsDatabase.ImportIdentifier.PartNumber,mapping);
  }
 }

 static void ValidateScratchCopy(string folder,string database,string partsRoot) {
  string expected=Path.Combine(folder,"EPLAN_partsBackup1.alk");
  string protectedPath=Path.GetFullPath(partsRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
  if(!String.Equals(database,expected,StringComparison.OrdinalIgnoreCase)||
     database.StartsWith(protectedPath,StringComparison.OrdinalIgnoreCase)||
     File.Exists(Path.Combine(folder,"snapshot.xml")))
   throw new InvalidOperationException("Upgrade requires a new job containing a copied Backup1 database outside configured master data");
  string data=Path.ChangeExtension(database,".adb");
  if(!Directory.Exists(data))throw new DirectoryNotFoundException("Scratch data directory missing");
  for(var directory=new DirectoryInfo(folder);directory!=null;directory=directory.Parent)
   if((directory.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Scratch job must use physical directories");
  foreach(string path in new[]{database,data}.Concat(Directory.EnumerateFileSystemEntries(data))) {
   FileAttributes attributes=File.GetAttributes(path);
   if((attributes&FileAttributes.ReparsePoint)!=0||(path!=data&&(attributes&FileAttributes.Directory)!=0))
    throw new InvalidOperationException("Scratch copy must contain physical native database files");
  }
  if(File.ReadAllLines(database).LastOrDefault()!="4.0")
   throw new InvalidOperationException("Scratch ALK does not identify the verified legacy schema");
 }
}
