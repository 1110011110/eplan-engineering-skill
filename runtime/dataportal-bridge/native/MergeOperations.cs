using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using Eplan.EplApi.MasterData;
public class MergeOperations {
 static string A(XElement e,string n){return (string)e.Attribute(n)??"";}
 static void Check(bool v,string m){if(!v)throw new InvalidDataException(m);}
 static string Key(XElement e){return String.Join("|",new[]{"kind","number","variant","name","class"}.Select(a=>Convert.ToBase64String(Encoding.UTF8.GetBytes(A(e,a)))));}
 static Dictionary<string,XElement> Index(XElement snapshot){var r=new Dictionary<string,XElement>(StringComparer.Ordinal);foreach(var e in snapshot.Elements("entity"))r.Add(Key(e),e);return r;}
 static string At(Dictionary<string,XElement> s,string k){return s.ContainsKey(k)?A(s[k],"hash"):"ABSENT";}
 static bool Same(Dictionary<string,XElement> a,Dictionary<string,XElement> b){return a.Count==b.Count&&a.All(x=>b.ContainsKey(x.Key)&&At(b,x.Key)==A(x.Value,"hash"));}
 static string CommonHash(XElement entity){var part=new XElement(entity.Element("data").Element("part"));part.Elements("variant").Remove();return ProductionMergeWorker.EntityHash(part);}
 static XElement Read(MDPartsDatabase db,string folder,string prefix,string database){string file=Path.Combine(folder,prefix+"-all-items.xml");db.ExportPartsDatabaseItems(file,MDPartsDatabase.DataFormat.XML,true,true,true,true,true,true);var s=ProductionMergeWorker.Snapshot(file,database);new XDocument(s).Save(Path.Combine(folder,prefix+"-snapshot.xml"));return s;}
 static string PlanDigest(XElement plan){var p=new XElement(plan);p.SetAttributeValue("operation","apply");if(p.Attribute("testFailureAfter")!=null)p.Attribute("testFailureAfter").Remove();using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(p.ToString(SaveOptions.DisableFormatting)))).Replace("-","").ToLowerInvariant();}
 static void Save(XElement journal,string folder){string target=Path.Combine(folder,"journal.xml"),temp=target+".tmp";using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){new XDocument(journal).Save(stream);if(A(journal,"writeMode")=="bulkInsert")stream.Flush(true);}if(File.Exists(target))File.Replace(temp,target,null);else File.Move(temp,target);}
 static void Remove(MDPartsDatabase db,XElement change) {
  string kind=A(change,"kind");
  if(kind=="part"){var v=db.GetPart(A(change,"number"),A(change,"variant"));if(v!=null)db.RemovePart(v);}
  else if(kind=="terminal"){var v=db.GetConnectionPointInfo(A(change,"name"));if(v!=null)db.RemoveConnectionPointInfo(v);}
  else if(kind=="construction"){var v=db.GetConstruction(A(change,"name"));if(v!=null)db.RemoveConstruction(v);}
  else if(kind=="accessorylist"){var v=db.GetAccessoryList(A(change,"name"));if(v!=null)db.RemoveAccessoryList(v);}
  else if(kind=="address"&&A(change,"class")=="12"){var v=db.GetManufacturer(A(change,"name"));if(v!=null)db.RemoveManufacturer(v);}
  else throw new InvalidDataException("Unsupported mutation entity kind");
 }
 static void Import(MDPartsDatabase db,string file,string mapping){db.ImportParts(file,"XPamImportXml",MDPartsDatabase.ImportMode.AppendNewRecords,false,MDPartsDatabase.ImportIdentifier.PartNumber,mapping);}
 static void VerifyResources(XElement plan){if(plan.Element("resources")!=null)foreach(var f in plan.Element("resources").Elements("file"))Check(ProductionMergeWorker.HashFile(A(f,"path"))==A(f,"sha256"),"Referenced resource changed or missing");}
 static void CheckScope(Dictionary<string,XElement> current,Dictionary<string,XElement> original,HashSet<string> changed){foreach(var k in current.Keys.Concat(original.Keys).Distinct())if(!changed.Contains(k))Check(At(current,k)==At(original,k),"Unplanned entity changed; preserve external changes");}
 static string PrepareBulkXml(string folder,string database,List<XElement> steps) {
  XElement batch=null,expectedHeader=null;
  var parts=new Dictionary<string,XElement>(StringComparer.Ordinal);
  foreach(var step in steps) {
   string file=A(step,"file");
   var source=XDocument.Load(file).Root;
   Check(ProductionMergeWorker.HashFile(file)==A(step,"sha256"),"Bulk source XML changed");
   var header=new XElement(source.Name,source.Attributes().Where(a=>a.Name!="count"&&a.Name!="database"));
   if(batch==null){expectedHeader=header;batch=new XElement(header);}
   else Check(XNode.DeepEquals(expectedHeader,header),"Bulk source XML headers differ");
   var item=new XElement(source.Elements().Single());
   if(A(step,"kind")=="part") {
    string number=A(step,"number");XElement sibling;
    if(parts.TryGetValue(number,out sibling)) {
     var family=new XElement(sibling);family.Elements("variant").Remove();
     var common=new XElement(item);common.Elements("variant").Remove();
     Check(ProductionMergeWorker.EntityHash(family)==ProductionMergeWorker.EntityHash(common),"Bulk part variants have differing common properties");
     sibling.Add(new XElement(item.Element("variant")));
     continue;
    }
    parts.Add(number,item);
   }
   batch.Add(item);
  }
  batch.SetAttributeValue("count",batch.Elements().Count());
  string path=Path.Combine(folder,"bulk-insert.xml");
  new XDocument(batch).Save(path);
  var actual=Index(ProductionMergeWorker.Snapshot(path,database));
  Check(actual.Count==steps.Count&&steps.All(s=>At(actual,Key(s))==A(s,"after")),"Bulk XML differs from the explicit plan");
  return path;
 }
 static void MarkBulkAttempt(XElement journal,string folder,List<XElement> steps) {
  foreach(var step in steps)step.SetAttributeValue("state","writing");
  journal.SetAttributeValue("state","applying");
  Save(journal,folder);
 }
 static void CheckBulkRecovery(XElement plan,XElement journal) {
  var changes=plan.Element("changes").Elements("change").ToList();
  var steps=journal.Elements("step").ToList();
  Check(A(plan,"bulkInsert")=="true"&&changes.Count>0&&changes.Count==steps.Count,"Bulk recovery journal differs from the plan");
  for(int i=0;i<steps.Count;i++) {
   var change=changes[i];var step=steps[i];
   Check(A(change,"mode")=="insert"&&A(step,"mode")=="insert"&&A(change,"before")=="ABSENT"&&A(step,"before")=="ABSENT"&&
    Key(step)==Key(change)&&A(step,"after")==A(change,"after"),"Bulk recovery journal step differs from the plan");
  }
 }
 static bool IsAttributableBulkInsert(XElement step,string hash) {
  string state=A(step,"state");
  return (state=="writing"||state=="written")&&hash==A(step,"after");
 }
 static void Restore(MDPartsDatabase db,string folder,string database,XElement journal,string mapping,XElement report) {
  Check(ProductionMergeWorker.HashFile(Path.Combine(folder,"before-snapshot.xml"))==A(journal,"beforeSnapshotSha256"),"Original recovery snapshot changed");
  var original=Index(XDocument.Load(Path.Combine(folder,"before-snapshot.xml")).Root);var steps=journal.Elements("step").ToList();var changed=new HashSet<string>(steps.Select(Key),StringComparer.Ordinal);
  var current=Index(Read(db,folder,"recovery-current",database));CheckScope(current,original,changed);
  bool bulk=A(journal,"writeMode")=="bulkInsert";
  if(bulk)foreach(var step in steps) {
   string key=Key(step),now=At(current,key);
   Check(At(original,key)=="ABSENT"&&(now=="ABSENT"||IsAttributableBulkInsert(step,now)),"Recovery cannot attribute changed bulk insertion to this job");
  }
  foreach(var step in steps.AsEnumerable().Reverse()) {
   string key=Key(step),now=At(current,key),before=A(step,"before");
   if(now==before)continue;
   Check(bulk?IsAttributableBulkInsert(step,now):now==A(step,"after")||now==A(step,"actualAfterHash")||(now=="ABSENT"&&A(step,"mode")=="update"&&A(step,"state")!="pending"),"Recovery cannot attribute changed target to this job");
   step.SetAttributeValue("recovery","started");Save(journal,folder);Remove(db,step);
   if(before!="ABSENT"){string file=A(step,"beforeFile");Check(ProductionMergeWorker.HashFile(file)==A(step,"beforeFileSha256"),"Recovery source changed");Import(db,file,mapping);}
   current=Index(Read(db,folder,"recovery-step",database));Check(At(current,key)==before,"Restored target differs from original");step.SetAttributeValue("recovery","restored");Save(journal,folder);
  }
  current=Index(Read(db,folder,"after",database));Check(Same(current,original),"Recovery did not match original full entity snapshot");journal.SetAttributeValue("state","rolledBack");Save(journal,folder);report.SetAttributeValue("rollbackConfirmed",true);report.SetAttributeValue("recoveryRequired",false);
 }
 public static MDPartsDatabase Run(MDPartsManagement manager,MDPartsDatabase databaseObject,string folder,string database,XElement plan,XElement currentSnapshot,XElement report) {
  MDPartsDatabase db=databaseObject;string operation=A(plan,"operation"),mapping=ProductionMergeWorker.ValidateMapping();
  string lockPath=Path.Combine(Path.GetDirectoryName(database),"EplanEngineeringDataPortal.merge.lock");
  using(var ownLock=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
   report.SetAttributeValue("lockScope","this_automation_only_not_EPLAN_editor");
   if(operation=="recover") {
    var saved=XDocument.Load(Path.Combine(folder,"journal.xml")).Root;Check(A(saved,"planSha256")==PlanDigest(plan),"Recovery plan changed");
    try{
     bool bulkRecovery=A(plan,"bulkInsert")=="true"&&plan.Element("changes").Elements("change").All(c=>A(c,"mode")=="insert");
     Check(bulkRecovery==(A(saved,"writeMode")=="bulkInsert"),"Recovery journal write mode differs from the plan");
     if(bulkRecovery)CheckBulkRecovery(plan,saved);
     Restore(db,folder,database,saved,mapping,report);return db;
    }catch{report.SetAttributeValue("recoveryRequired",true);throw;}
   }
   Check(!File.Exists(Path.Combine(folder,"journal.xml")),"An existing journal must be recovered or reconciled first");
   string expectedFile=A(plan,"expectedSnapshot");Check(ProductionMergeWorker.HashFile(expectedFile)==A(plan,"expectedSnapshotHash"),"Expected snapshot file changed");
   var original=Index(XDocument.Load(expectedFile).Root);var current=Index(currentSnapshot);Check(Same(original,current),"Database changed after planning");
   var changes=plan.Element("changes").Elements("change").ToList();Check(changes.Count>0,"Empty apply plan");var changedKeys=new HashSet<string>(StringComparer.Ordinal);var desired=new Dictionary<string,XElement>(original,StringComparer.Ordinal);
   var journal=new XElement("mergeJournal",new XAttribute("state","prepared"),new XAttribute("planSha256",PlanDigest(plan)),new XAttribute("database",database));
   bool bulkInsert=A(plan,"bulkInsert")=="true"&&changes.All(c=>A(c,"mode")=="insert");
   report.SetAttributeValue("writeMode",bulkInsert?"bulkInsert":"serial");
   if(bulkInsert)journal.SetAttributeValue("writeMode","bulkInsert");
   int sequence=0;
   foreach(var change in changes) {
    string key=Key(change),before=A(change,"before"),mode=A(change,"mode"),kind=A(change,"kind");Check(changedKeys.Add(key),"Duplicate planned entity");Check(kind=="part"||kind=="terminal"||kind=="construction"||kind=="accessorylist"||(kind=="address"&&A(change,"class")=="12"),"Unsupported mutation entity kind");
    Check(At(original,key)==before,"Target precondition mismatch");Check(mode=="insert"?before=="ABSENT":mode=="update"&&before!="ABSENT"&&kind=="part","Only part updates and dependency inserts are allowed");
    string file=A(change,"file");Check(ProductionMergeWorker.HashFile(file)==A(change,"sha256"),"Change XML changed");
    var imported=ProductionMergeWorker.Snapshot(file,database);var entities=imported.Elements("entity").ToList();Check(entities.Count==1&&Key(entities[0])==key&&A(entities[0],"hash")==A(change,"after"),"Change XML must be exactly the planned normalized entity");desired[key]=entities[0];
    if(kind=="part")foreach(var sibling in original.Values.Where(e=>A(e,"kind")=="part"&&A(e,"number")==A(change,"number")&&Key(e)!=key))Check(CommonHash(sibling)==CommonHash(entities[0]),"Common part properties across multiple variants require separate family migration; no writes made");
    var step=new XElement(change);step.Name="step";step.SetAttributeValue("index",++sequence);step.SetAttributeValue("state","pending");
    if(before!="ABSENT") {string beforeFile=Path.Combine(folder,"before-"+sequence.ToString("D4")+".xml");var container=new XElement(XDocument.Load(Path.Combine(folder,"all-items.xml")).Root);container.RemoveNodes();container.Add(new XElement(original[key].Element("data").Elements().Single()));new XDocument(container).Save(beforeFile);step.SetAttributeValue("beforeFile",beforeFile);step.SetAttributeValue("beforeFileSha256",ProductionMergeWorker.HashFile(beforeFile));}
    journal.Add(step);
   }
   var steps=journal.Elements("step").ToList();
   int failureAfter=0;
   bool injectBulkFailure=bulkInsert&&Int32.TryParse(A(plan,"testFailureAfter"),out failureAfter)&&failureAfter>0&&failureAfter<=steps.Count;
   var bulkSteps=injectBulkFailure?steps.Take(failureAfter).ToList():steps;
   string bulkFile=bulkInsert?PrepareBulkXml(folder,database,bulkSteps):null;
   if(bulkInsert)journal.SetAttributeValue("bulkXmlSha256",ProductionMergeWorker.HashFile(bulkFile));
   VerifyResources(plan);
   File.Copy(Path.Combine(folder,"all-items.xml"),Path.Combine(folder,"before-all-items.xml"),false);new XDocument(currentSnapshot).Save(Path.Combine(folder,"before-snapshot.xml"));
   journal.SetAttributeValue("beforeSnapshotSha256",ProductionMergeWorker.HashFile(Path.Combine(folder,"before-snapshot.xml")));
   // Official backup + independent restoration into this new job folder, never over the live database.
   db.Close();db=null;
   var restored=(MDPartsDatabase)System.Reflection.Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"BackupActionOperations.dll")).GetType("BackupActionOperations").GetMethod("Run").Invoke(null,new object[]{manager,folder,database,currentSnapshot,report});restored.Close();
   db=manager.OpenDatabase(database);current=Index(Read(db,folder,"after-backup",database));Check(Same(original,current),"Database changed while backup was made");
   journal.SetAttributeValue("state","backedUp");Save(journal,folder);
   try {
    if(bulkInsert) {
     VerifyResources(plan);
     Check(ProductionMergeWorker.HashFile(bulkFile)==A(journal,"bulkXmlSha256"),"Bulk XML changed before import");
     MarkBulkAttempt(journal,folder,bulkSteps);
     Import(db,bulkFile,mapping);
     if(injectBulkFailure)throw new InvalidOperationException("Injected isolated-test failure before bulk readback");
     current=Index(Read(db,folder,"after",database));
     foreach(var step in steps) {
      step.SetAttributeValue("actualAfterHash",At(current,Key(step)));
      step.SetAttributeValue("state","written");
     }
     Save(journal,folder);
    } else {
     int done=0;
     foreach(var step in steps) {
      string key=Key(step);current=Index(Read(db,folder,"pre-step",database));CheckScope(current,original,changedKeys);Check(At(current,key)==A(step,"before"),"Target changed immediately before write");
      step.SetAttributeValue("state","writing");journal.SetAttributeValue("state","applying");Save(journal,folder);
      if(A(step,"mode")=="update")Remove(db,step);Import(db,A(step,"file"),mapping);
      current=Index(Read(db,folder,"post-step",database));step.SetAttributeValue("actualAfterHash",At(current,key));step.SetAttributeValue("state","written");Save(journal,folder);Check(At(current,key)==A(step,"after"),"Native write differs from normalized candidate");
      done++;if(A(plan,"testFailureAfter")==done.ToString())throw new InvalidOperationException("Injected isolated-test failure");
     }
     current=Index(Read(db,folder,"after",database));
    }
    Check(Same(current,desired),"Full database result differs from explicit plan");VerifyResources(plan);journal.SetAttributeValue("state","verified");Save(journal,folder);report.SetAttributeValue("dataVerified",true);report.SetAttributeValue("rollbackConfirmed",false);report.SetAttributeValue("recoveryRequired",false);report.SetAttributeValue("appliedChanges",changes.Count);report.SetAttributeValue("afterEntities",current.Count);return db;
   }catch {
    try{Restore(db,folder,database,journal,mapping,report);}catch{journal.SetAttributeValue("state","recoveryRequired");Save(journal,folder);report.SetAttributeValue("recoveryRequired",true);}db.Close();throw;
   }
  }
 }
}
