using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

// Applies the 64-bit Steam callback fix to the player's OWN Assembly-CSharp-firstpass.dll.
// The callback "this pointer" is passed explicitly, and the three native callback delegates use the cdecl convention.
public static class FixSteam {
  static readonly HashSet<string> Names = new HashSet<string> { "OnRunCallback", "OnRunCallResult", "OnGetCallbackSizeBytes" };

  public static int Main(string[] a) {
    Console.WriteLine("Fire Pro Wrestling World - 64-bit Steam callback fix");
    string path = a.Length > 0 ? a[0] : "Assembly-CSharp-firstpass.dll";
    int rc = Run(path);
    if (a.Length == 0 || rc != 0) { Console.WriteLine(); Console.WriteLine("Press Enter to close."); try { Console.ReadLine(); } catch { } }
    return rc;
  }

  static void InsertFirst(MethodDef m, TypeSig t) {
    m.MethodSig.Params.Insert(0, t);
    foreach (var pd in m.ParamDefs) if (pd.Sequence > 0) pd.Sequence = (ushort)(pd.Sequence + 1);
    
    m.Parameters.UpdateParameterTypes();
  }

  static int Run(string path) {
    if (!File.Exists(path)) { Console.WriteLine("Cannot find: " + path + "\nDrag Assembly-CSharp-firstpass.dll onto this program, or run it from the Managed folder."); return 1; }
    ModuleDefMD mod;
    try { mod = ModuleDefMD.Load(path); } catch (Exception e) { Console.WriteLine("Cannot read that file: " + e.Message); return 1; }
    if (mod.Assembly == null || mod.Assembly.Name.String != "Assembly-CSharp-firstpass") { Console.WriteLine("That is not Assembly-CSharp-firstpass.dll."); return 1; }

    var types = mod.GetTypes().ToList();
    var cb = types.FirstOrDefault(t => t.FullName == "Steamworks.Callback`1");
    var cr = types.FirstOrDefault(t => t.FullName == "Steamworks.CallResult`1");
    var vt = types.FirstOrDefault(t => t.FullName == "Steamworks.CCallbackBaseVTable");
    if (cb == null || cr == null || vt == null) { Console.WriteLine("This file does not look like the expected game version (Steamworks callback classes not found). Nothing changed."); return 1; }

    var targets = new List<MethodDef>();
    foreach (var t in new[] { cb, cr }) foreach (var m in t.Methods) if (Names.Contains(m.Name.String) && m.HasBody) targets.Add(m);
    if (targets.Count < 6) { Console.WriteLine("Unexpected layout (found " + targets.Count + " callback methods, expected 6). Nothing changed."); return 1; }
    foreach (var m in targets) {
      int want = m.Name.String == "OnRunCallback" ? 1 : m.Name.String == "OnRunCallResult" ? 3 : 0;
      if (m.MethodSig.Params.Count == want + 1) { Console.WriteLine("This file already has the fix. Nothing to do."); return 0; }
      if (m.MethodSig.Params.Count != want) { Console.WriteLine("Unexpected method shape in " + m.FullName + ". Nothing changed."); return 1; }
    }

    var intPtr = mod.CorLibTypes.IntPtr;
    // 1) the managed callback methods get an explicit first argument
    foreach (var m in targets) {
      var body = m.Body;
      body.SimplifyMacros(m.Parameters);
      var uses = new List<KeyValuePair<Instruction, int>>();
      foreach (var ins in body.Instructions) {
        var p = ins.Operand as Parameter;
        if (p != null && p.IsNormalMethodParameter) uses.Add(new KeyValuePair<Instruction, int>(ins, p.MethodSigIndex));
      }
      InsertFirst(m, intPtr);
      foreach (var u in uses) u.Key.Operand = m.Parameters[u.Value + 2];
      body.OptimizeMacros();
    }
    // 2) the three native delegates
    foreach (var d in vt.NestedTypes.Where(n => n.Name.String == "RunCBDel" || n.Name.String == "RunCRDel" || n.Name.String == "GetCallbackSizeBytesDel")) {
      foreach (var m in d.Methods) if (m.Name.String == "Invoke" || m.Name.String == "BeginInvoke") InsertFirst(m, intPtr);
      foreach (var ca in d.CustomAttributes)
        if (ca.TypeFullName == "System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute" && ca.ConstructorArguments.Count == 1 && ca.ConstructorArguments[0].Value is int && (int)ca.ConstructorArguments[0].Value == 3) {
          var arg = ca.ConstructorArguments[0]; arg.Value = 2; ca.ConstructorArguments[0] = arg; }
    }
    // 3) every reference to the changed methods (ldftn in the callback setup code) gets the new signature
    var fixedRefs = new HashSet<MemberRef>();
    int refs = 0;
    foreach (var t in types) foreach (var m in t.Methods) {
      if (!m.HasBody) continue;
      foreach (var ins in m.Body.Instructions) {
        var mr = ins.Operand as MemberRef;
        if (mr == null || !mr.IsMethodRef || !Names.Contains(mr.Name.String)) continue;
        string tn = mr.DeclaringType == null ? "" : mr.DeclaringType.FullName;
        if (!(tn.StartsWith("Steamworks.Callback`1") || tn.StartsWith("Steamworks.CallResult`1"))) continue;
        if (!fixedRefs.Add(mr)) continue;
        mr.MethodSig.Params.Insert(0, intPtr); refs++;
      }
    }
    if (refs < 6) { Console.WriteLine("Unexpected: only " + refs + " references updated (expected 6). Nothing changed."); return 1; }

    try {
    string tmp = path + ".new";
    var opts = new ModuleWriterOptions(mod);
    opts.MetadataOptions.Flags |= MetadataFlags.PreserveAll;
    opts.Logger = DummyLogger.NoThrowInstance;
    mod.Write(tmp, opts);
    mod.Dispose();
    string bak = path + ".before-64bit-fix.bak";
    if (!File.Exists(bak)) File.Copy(path, bak);
    File.Copy(tmp, path, true); File.Delete(tmp);
    Console.WriteLine("Done. Your original was saved as: " + Path.GetFileName(bak));
    return 0;
    } catch (UnauthorizedAccessException) {
      Console.WriteLine("Windows would not let this program change the file (access denied). Nothing was changed.\nTry again by right-clicking FixSteam.exe and choosing Run as administrator,\nor copy the game folder somewhere outside Program Files first.");
      return 1;
    } catch (IOException e) {
      Console.WriteLine("Could not write the file: " + e.Message + "\nIs the game still running? Close it and try again. Your original file was not replaced.");
      return 1;
    }
  }
}
