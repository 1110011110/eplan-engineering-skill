using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Eplan.EplApi.MasterData;
using Eplan.EplApi.ApplicationFramework;
public class BackupActionOperations {
 public static MDPartsDatabase Run(MDPartsManagement manager,string folder,string database,XElement snapshot,XElement report) {
  string backupFolder=Path.Combine(folder,"backup"),restoreFolder=Path.Combine(folder,"restored");
  if(Directory.Exists(backupFolder)||Directory.Exists(restoreFolder))throw new InvalidOperationException("Backup and restore folders must be new");Directory.CreateDirectory(backupFolder);Directory.CreateDirectory(restoreFolder);
  var context=new ActionCallingContext();context.AddParameter("TYPE","MASTERDATA");context.AddParameter("MDTYPE","ARTICLES");context.AddParameter("FILENAME",database);context.AddParameter("SOURCEPATH",Path.GetDirectoryName(database));context.AddParameter("DESTINATIONPATH",backupFolder);context.AddParameter("ARCHIVENAME","parts-backup");
  if(!new CommandLineInterpreter().Execute("backup",context))throw new InvalidOperationException("Official backup Action returned false");
  string[] archives=Directory.GetFiles(backupFolder);if(archives.Length!=1)throw new InvalidDataException("Unexpected backup output count");report.Add(new XElement("archive",new XAttribute("path",archives[0]),new XAttribute("sha256",ProductionMergeWorker.HashFile(archives[0]))));
  var restore=new ActionCallingContext();restore.AddParameter("TYPE","MASTERDATA");restore.AddParameter("ARCHIVENAME",archives[0]);restore.AddParameter("DESTINATIONPATH",restoreFolder);
  if(!new CommandLineInterpreter().Execute("restore",restore))throw new InvalidOperationException("Official restore Action returned false");
  string[] restored=Directory.GetFiles(restoreFolder,"*.alk",SearchOption.AllDirectories);if(restored.Length!=1)throw new InvalidDataException("Restored database not found");
  var db=manager.OpenDatabase(restored[0]);string restoredExport=Path.Combine(folder,"restored-all-items.xml");db.ExportPartsDatabaseItems(restoredExport,MDPartsDatabase.DataFormat.XML,true,true,true,true,true,true);var actual=ProductionMergeWorker.Snapshot(restoredExport,restored[0]);new XDocument(actual).Save(Path.Combine(folder,"restored-snapshot.xml"));
  if(!snapshot.Elements("entity").Select(e=>(string)e.Attribute("hash")).OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(actual.Elements("entity").Select(e=>(string)e.Attribute("hash")).OrderBy(x=>x,StringComparer.Ordinal)))throw new InvalidDataException("Restored entity content differs");
  report.Add(new XElement("restore",new XAttribute("database",restored[0]),new XAttribute("entityHashesMatched",true)));return db;
 }
}
