// ComCompat - checks that a build keeps the COM surface of SeleniumBasic 2.0.9.0.
//
//   ComCompat export <assembly.dll> <out.tlb> win32|win64   (what TlbExp.exe does)
//   ComCompat dumptlb <file.tlb>                              (canonical text of a type library)
//   ComCompat dumpreg <assembly.dll>                          (ProgID / CLSID registrations)
//
// The dumps are plain sorted text so that a baseline taken from the original
// release can be diffed against a new build. Help strings are left out on
// purpose: only what a VBA / VBScript caller binds to is listed.
//
// Copyright (c) 2026, contributors to this fork. BSD-3-Clause (see LICENSE.txt).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using FUNCDESC = System.Runtime.InteropServices.ComTypes.FUNCDESC;
using TYPEDESC = System.Runtime.InteropServices.ComTypes.TYPEDESC;
using TYPEATTR = System.Runtime.InteropServices.ComTypes.TYPEATTR;
using TYPELIBATTR = System.Runtime.InteropServices.ComTypes.TYPELIBATTR;
using VARDESC = System.Runtime.InteropServices.ComTypes.VARDESC;
using ELEMDESC = System.Runtime.InteropServices.ComTypes.ELEMDESC;
using TYPEKIND = System.Runtime.InteropServices.ComTypes.TYPEKIND;
using TYPEFLAGS = System.Runtime.InteropServices.ComTypes.TYPEFLAGS;
using VARKIND = System.Runtime.InteropServices.ComTypes.VARKIND;
using PARAMFLAG = System.Runtime.InteropServices.ComTypes.PARAMFLAG;

static class Program {

    static int Main(string[] args) {
        Console.Out.NewLine = "\n";
        try {
            if (args.Length == 4 && args[0] == "export")
                return Export(args[1], args[2], args[3]);
            if (args.Length == 2 && args[0] == "dumptlb")
                return DumpTlb(args[1]);
            if (args.Length == 2 && args[0] == "dumpreg")
                return DumpReg(args[1]);
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 2;
        }
        Console.Error.WriteLine("usage: ComCompat export <dll> <out.tlb> win32|win64 | dumptlb <tlb> | dumpreg <dll>");
        return 1;
    }

    // ---------------------------------------------------------------- export

    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void LoadTypeLibEx(string file, int regkind, out ITypeLib lib);

    [DllImport("oleaut32.dll", PreserveSig = false)]
    static extern void LoadRegTypeLib(ref Guid guid, short major, short minor, int lcid, out ITypeLib lib);

    [ComImport, Guid("00020406-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICreateTypeLib {
        void CreateTypeInfo(); void SetName(); void SetVersion(); void SetGuid(); void SetDocString();
        void SetHelpFileName(); void SetHelpContext(); void SetLcid(); void SetLibFlags();
        void SaveAllChanges();
    }

    class Sink : ITypeLibExporterNotifySink {
        public void ReportEvent(ExporterEventKind kind, int code, string msg) {
            if (kind != ExporterEventKind.NOTIF_TYPECONVERTED)
                Console.Error.WriteLine("tlbexp: " + kind + " " + msg);
        }
        public object ResolveRef(Assembly asm) {
            // Referenced assemblies (mscorlib, System.Drawing...) have their own
            // registered type libraries, as TlbExp.exe assumes.
            Guid guid = Marshal.GetTypeLibGuidForAssembly(asm);
            int major, minor;
            Marshal.GetTypeLibVersionForAssembly(asm, out major, out minor);
            ITypeLib lib;
            LoadRegTypeLib(ref guid, (short)major, (short)minor, 0, out lib);
            return lib;
        }
    }

    static int Export(string dll, string outTlb, string platform) {
        Assembly asm = Assembly.LoadFrom(Path.GetFullPath(dll));
        var flags = platform == "win64" ? TypeLibExporterFlags.ExportAs64Bit : TypeLibExporterFlags.ExportAs32Bit;
        string full = Path.GetFullPath(outTlb);
        if (File.Exists(full)) File.Delete(full);
        object lib = new TypeLibConverter().ConvertAssemblyToTypeLib(asm, full, flags, new Sink());
        ((ICreateTypeLib)lib).SaveAllChanges();
        Console.WriteLine("exported " + full);
        return 0;
    }

    // --------------------------------------------------------------- dumptlb

    static int DumpTlb(string file) {
        ITypeLib lib;
        LoadTypeLibEx(Path.GetFullPath(file), 2 /*REGKIND_NONE*/, out lib);
        var w = Console.Out;

        IntPtr pAttr;
        lib.GetLibAttr(out pAttr);
        var la = (TYPELIBATTR)Marshal.PtrToStructure(pAttr, typeof(TYPELIBATTR));
        lib.ReleaseTLibAttr(pAttr);
        string libName, d1, d3; int hc;
        lib.GetDocumentation(-1, out libName, out d1, out hc, out d3);
        w.WriteLine("library {0} {{{1}}} v{2}.{3} lcid={4} syskind={5} flags={6}",
            libName, la.guid.ToString().ToUpperInvariant(), la.wMajorVerNum, la.wMinorVerNum,
            la.lcid, la.syskind, la.wLibFlags);

        var blocks = new List<string>();
        int n = lib.GetTypeInfoCount();
        for (int i = 0; i < n; i++) {
            ITypeInfo ti;
            lib.GetTypeInfo(i, out ti);
            blocks.Add(DumpTypeInfo(ti));
        }
        blocks.Sort(StringComparer.Ordinal);
        foreach (var b in blocks) w.Write(b);
        return 0;
    }

    static string Name(ITypeInfo ti) {
        string name, doc, help; int ctx;
        ti.GetDocumentation(-1, out name, out doc, out ctx, out help);
        return name;
    }

    static string DumpTypeInfo(ITypeInfo ti) {
        var sb = new StringBuilder();
        IntPtr p;
        ti.GetTypeAttr(out p);
        var ta = (TYPEATTR)Marshal.PtrToStructure(p, typeof(TYPEATTR));
        try {
            sb.AppendFormat("\n{0} {1} {{{2}}} flags={3} cbVft={4} cbSize={5} align={6}",
                ta.typekind, Name(ti), ta.guid.ToString().ToUpperInvariant(), ta.wTypeFlags,
                ta.cbSizeVft, ta.cbSizeInstance, ta.cbAlignment);
            if (ta.typekind == TYPEKIND.TKIND_ALIAS)
                sb.Append(" = " + TypeDesc(ti, ta.tdescAlias));
            sb.Append('\n');

            for (int i = 0; i < ta.cImplTypes; i++) {
                int href; System.Runtime.InteropServices.ComTypes.IMPLTYPEFLAGS implFlags;
                ti.GetRefTypeOfImplType(i, out href);
                ti.GetImplTypeFlags(i, out implFlags);
                ITypeInfo rt;
                ti.GetRefTypeInfo(href, out rt);
                sb.AppendFormat("  implements {0} flags={1}\n", Name(rt), implFlags);
                // a dual interface shows its vtable half through href -1
            }

            for (int i = 0; i < ta.cFuncs; i++) {
                IntPtr pf;
                ti.GetFuncDesc(i, out pf);
                var fd = (FUNCDESC)Marshal.PtrToStructure(pf, typeof(FUNCDESC));
                try { sb.Append(DumpFunc(ti, fd)); }
                finally { ti.ReleaseFuncDesc(pf); }
            }

            for (int i = 0; i < ta.cVars; i++) {
                IntPtr pv;
                ti.GetVarDesc(i, out pv);
                var vd = (VARDESC)Marshal.PtrToStructure(pv, typeof(VARDESC));
                try {
                    string[] names = new string[1]; int cn;
                    ti.GetNames(vd.memid, names, 1, out cn);
                    string val = "";
                    if (vd.varkind == VARKIND.VAR_CONST)
                        val = " = " + VariantText(vd.desc.lpvarValue);
                    sb.AppendFormat("  var {0} memid={1} {2} kind={3} flags={4}{5}\n",
                        names[0], Hex(vd.memid), TypeDesc(ti, vd.elemdescVar.tdesc), vd.varkind, vd.wVarFlags, val);
                } finally { ti.ReleaseVarDesc(pv); }
            }

            // the vtable half of a dual interface
            if (ta.typekind == TYPEKIND.TKIND_DISPATCH && (ta.wTypeFlags & TYPEFLAGS.TYPEFLAG_FDUAL) != 0) {
                try {
                    int href;
                    ti.GetRefTypeOfImplType(-1, out href);
                    ITypeInfo vt;
                    ti.GetRefTypeInfo(href, out vt);
                    string inner = DumpTypeInfo(vt);
                    foreach (var line in inner.Split('\n'))
                        if (line.Length > 0) sb.Append("  | " + line.TrimStart() + "\n");
                } catch (COMException) { }
            }
        } finally {
            ti.ReleaseTypeAttr(p);
        }
        return sb.ToString();
    }

    static string DumpFunc(ITypeInfo ti, FUNCDESC fd) {
        var names = new string[fd.cParams + 1];
        int cn;
        ti.GetNames(fd.memid, names, names.Length, out cn);
        var sb = new StringBuilder();
        sb.AppendFormat("  func {0} memid={1} {2} {3} call={4} vft={5} flags={6} opt={7} -> {8}\n",
            names[0], Hex(fd.memid), fd.invkind, fd.funckind, fd.callconv, fd.oVft,
            fd.wFuncFlags, fd.cParamsOpt, TypeDesc(ti, fd.elemdescFunc.tdesc));
        int size = Marshal.SizeOf(typeof(ELEMDESC));
        for (int i = 0; i < fd.cParams; i++) {
            var ed = (ELEMDESC)Marshal.PtrToStructure(new IntPtr(fd.lprgelemdescParam.ToInt64() + i * size), typeof(ELEMDESC));
            var pd = ed.desc.paramdesc;
            string pname = (i + 1 < cn) ? names[i + 1] : "?";
            string def = "";
            if ((pd.wParamFlags & PARAMFLAG.PARAMFLAG_FHASDEFAULT) != 0 && pd.lpVarValue != IntPtr.Zero)
                def = " = " + VariantText(new IntPtr(pd.lpVarValue.ToInt64() + 8)); // PARAMDESCEX.varDefaultValue
            sb.AppendFormat("    param {0} {1} flags={2}{3}\n", pname, TypeDesc(ti, ed.tdesc), pd.wParamFlags, def);
        }
        return sb.ToString();
    }

    static string TypeDesc(ITypeInfo ti, TYPEDESC td) {
        var vt = (VarEnum)td.vt;
        switch (vt) {
            case VarEnum.VT_PTR:
                return TypeDesc(ti, (TYPEDESC)Marshal.PtrToStructure(td.lpValue, typeof(TYPEDESC))) + "*";
            case VarEnum.VT_SAFEARRAY:
                return "SAFEARRAY(" + TypeDesc(ti, (TYPEDESC)Marshal.PtrToStructure(td.lpValue, typeof(TYPEDESC))) + ")";
            case VarEnum.VT_CARRAY:
                return "CARRAY";
            case VarEnum.VT_USERDEFINED:
                ITypeInfo rt;
                ti.GetRefTypeInfo(unchecked((int)td.lpValue.ToInt64()), out rt);
                ITypeLib rl; int idx;
                rt.GetContainingTypeLib(out rl, out idx);
                string ln, a, c; int h;
                rl.GetDocumentation(-1, out ln, out a, out h, out c);
                return ln + "." + Name(rt);
            default:
                return vt.ToString().Substring(3);
        }
    }

    static string VariantText(IntPtr pVariant) {
        short vt = Marshal.ReadInt16(pVariant);
        object v = Marshal.GetObjectForNativeVariant(pVariant);
        string s = v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture);
        if (v is string) s = "\"" + s + "\"";
        return ((VarEnum)vt).ToString().Substring(3) + ":" + s;
    }

    static string Hex(int memid) {
        return "0x" + memid.ToString("X8");
    }

    // --------------------------------------------------------------- dumpreg

    static int DumpReg(string dll) {
        Assembly asm = Assembly.LoadFrom(Path.GetFullPath(dll));
        var lines = new List<string>();
        lines.Add("assembly " + asm.GetName().Name + " typelib={" +
            Marshal.GetTypeLibGuidForAssembly(asm).ToString().ToUpperInvariant() + "}");
        var reg = new RegistrationServices();
        foreach (Type t in reg.GetRegistrableTypesInAssembly(asm)) {
            string clsid = Marshal.GenerateGuidForType(t).ToString().ToUpperInvariant();
            string progid = Marshal.GenerateProgIdForType(t);
            string def = "";
            var dflt = (ComDefaultInterfaceAttribute)Attribute.GetCustomAttribute(t, typeof(ComDefaultInterfaceAttribute));
            if (dflt != null) def = " default=" + dflt.Value.Name;
            var ci = (ClassInterfaceAttribute)Attribute.GetCustomAttribute(t, typeof(ClassInterfaceAttribute));
            string cit = ci == null ? "" : " classinterface=" + ci.Value;
            lines.Add(string.Format("class {0} progid={1} clsid={{{2}}}{3}{4}", t.FullName, progid, clsid, def, cit));
        }
        lines.Sort(StringComparer.Ordinal);
        foreach (var l in lines) Console.WriteLine(l);
        return 0;
    }
}
