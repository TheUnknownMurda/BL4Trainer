using System.Globalization;

namespace BL4Trainer.Core.Live;

/// <summary>Offsets internes d'Unreal Engine 5, détectés au lancement (aucune valeur figée par version).</summary>
public sealed class UEOffsets
{
    public int ItemStride { get; set; }
    public int NameLenShift { get; set; }
    public int NameLenMask { get; set; }
    public int StructSuper { get; set; }
    public int StructChildProperties { get; set; }
    public int StructPropertiesSize { get; set; }
    public int FieldClass { get; set; }
    public int FieldNext { get; set; }
    public int FieldName { get; set; }
    public int PropArrayDim { get; set; }
    public int PropElementSize { get; set; }
    public int PropOffset { get; set; }
    public int PropBase { get; set; }
    /// <summary>FArrayProperty::Inner (après ArrayFlags selon les versions du moteur).</summary>
    public int ArrayInner { get; set; }

    public override string ToString() =>
        $"item=0x{ItemStride:X} name>>{NameLenShift} | UStruct[super=0x{StructSuper:X} props=0x{StructChildProperties:X} size=0x{StructPropertiesSize:X}] " +
        $"| FField[class=0x{FieldClass:X} next=0x{FieldNext:X} name=0x{FieldName:X}] " +
        $"| FProperty[dim=0x{PropArrayDim:X} elem=0x{PropElementSize:X} offset=0x{PropOffset:X} extra=0x{PropBase:X} inner=0x{ArrayInner:X}]";
}

/// <summary>Une propriété réfléchie (FProperty) d'une classe ou d'une structure du jeu.</summary>
public sealed class UProperty
{
    public required ulong Address { get; init; }
    public required ulong Owner { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required int Offset { get; init; }
    public required int ElementSize { get; init; }
    public required int ArrayDim { get; init; }
    /// <summary>Struct : UScriptStruct* ; Object : UClass* ; Array : FProperty* interne ; Byte : UEnum*.</summary>
    public ulong Extra { get; init; }
    public byte BoolByteOffset { get; init; }
    public byte BoolFieldMask { get; init; }

    public bool IsObjectRef => Type is "ObjectProperty" or "ObjectPtrProperty" or "ClassProperty" or "ClassPtrProperty" or "InterfaceProperty";
}

/// <summary>
/// Lecture de la réflexion Unreal Engine 5 depuis l'extérieur du processus :
/// table des noms (FNamePool), tableau des objets (FUObjectArray), classes et propriétés.
/// </summary>
public sealed class UnrealRuntime
{
    const int ChunkSize = 64 * 1024;
    const int ScanChunk = 4 << 20;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public ProcessMemory Mem { get; }
    public ulong NamePool { get; private set; }
    public ulong ObjObjects { get; private set; }
    public UEOffsets Off { get; } = new();

    readonly Action<string> _log;
    readonly Dictionary<int, string> _names = [];
    readonly Dictionary<string, ulong> _types = new(StringComparer.Ordinal);
    readonly Dictionary<ulong, List<UProperty>> _declared = [];
    readonly Dictionary<(ulong, string), UProperty?> _lookup = [];
    readonly Dictionary<ulong, string> _objNames = [];

    UnrealRuntime(ProcessMemory mem, Action<string>? log)
    {
        Mem = mem;
        _log = log ?? (_ => { });
    }

    public static UnrealRuntime Attach(ProcessMemory mem, Action<string>? log = null)
    {
        var rt = new UnrealRuntime(mem, log);
        var data = mem.ReadModuleDataSections();
        rt._log($"Module : {data.Count} zones de données ({data.Sum(d => (long)d.Data.Length) >> 20} Mo)");
        rt.FindNamePool(data);
        rt.FindObjectArray(data);
        rt.IndexTypes();
        rt.FindReflectionOffsets();
        return rt;
    }

    static bool IsPtr(ulong p) => ProcessMemory.IsValidPtr(p);

    // ================================================================ noms

    void FindNamePool(List<(ulong Base, byte[] Data)> moduleData)
    {
        // Le premier bloc de la table des noms commence toujours par "None", "ByteProperty", "IntProperty"…
        foreach (var block0 in FindNameBlockCandidates())
        {
            ulong slot = FindQword(moduleData, block0);
            if (slot == 0) continue;
            ulong pool = slot - 0x10;                       // FNamePool { FRWLock; uint32 CurrentBlock; uint32 Cursor; uint8* Blocks[] }
            uint currentBlock = Mem.Read<uint>(pool + 8);
            if (currentBlock >= 8192 || !IsPtr(Mem.Ptr(pool + 0x10 + currentBlock * 8UL) & ~7UL)) continue;

            ushort h0 = Mem.Read<ushort>(block0), h3 = Mem.Read<ushort>(block0 + 6);
            foreach (var (shift, mask) in new[] { (6, 0x3FF), (1, 0x7FFF), (0, 0x3FF) })
            {
                if (((h0 >> shift) & mask) != 4 || ((h3 >> shift) & mask) != 12) continue;
                NamePool = pool;
                Off.NameLenShift = shift;
                Off.NameLenMask = mask;
                _log($"FNamePool : 0x{pool:X} ({currentBlock + 1} blocs)");
                return;
            }
        }
        throw new InvalidOperationException("Table des noms (FNamePool) introuvable.");
    }

    IEnumerable<ulong> FindNameBlockCandidates()
    {
        var needle = "ByteProperty"u8.ToArray();
        foreach (var r in Mem.Regions())
        {
            if (r.Type != Native.MEM_PRIVATE || !r.IsReadWrite) continue;
            for (ulong off = 0; off < r.Size; off += ScanChunk)
            {
                int len = (int)Math.Min((ulong)ScanChunk + 64, r.Size - off);
                var buf = Mem.ReadBytes(r.Base + off, len);
                if (buf is null) continue;
                int pos = 0;
                while (true)
                {
                    int i = buf.AsSpan(pos).IndexOf(needle);
                    if (i < 0) break;
                    int at = pos + i;
                    if (at >= 8 && at + 25 <= buf.Length
                        && buf.AsSpan(at - 6, 4).SequenceEqual("None"u8)
                        && buf.AsSpan(at + 14, 11).SequenceEqual("IntProperty"u8))
                        yield return r.Base + off + (ulong)(at - 8);
                    pos = at + 1;
                }
            }
        }
    }

    static ulong FindQword(List<(ulong Base, byte[] Data)> data, ulong value)
    {
        foreach (var (b, d) in data)
            for (int i = 0; i + 8 <= d.Length; i += 8)
                if (BitConverter.ToUInt64(d, i) == value) return b + (ulong)i;
        return 0;
    }

    public string GetName(int comparisonIndex)
    {
        if (_names.TryGetValue(comparisonIndex, out var s)) return s;
        s = "";
        uint block = (uint)comparisonIndex >> 16;
        uint offset = (uint)(comparisonIndex & 0xFFFF) * 2;
        if (block < 8192)
        {
            ulong blockPtr = Mem.Ptr(NamePool + 0x10 + block * 8UL);
            if (blockPtr != 0)
            {
                ushort h = Mem.Read<ushort>(blockPtr + offset);
                int len = (h >> Off.NameLenShift) & Off.NameLenMask;
                if (len is > 0 and < 1024)
                    s = (h & 1) != 0 ? Mem.ReadUtf16(blockPtr + offset + 2, len) : Mem.ReadLatin1(blockPtr + offset + 2, len);
            }
        }
        _names[comparisonIndex] = s;
        return s;
    }

    public string ReadFName(ulong address)
    {
        var s = GetName(Mem.Read<int>(address));
        int number = Mem.Read<int>(address + 4);
        return number > 0 ? s + "_" + (number - 1).ToString(Inv) : s;
    }

    // ================================================================ objets

    void FindObjectArray(List<(ulong Base, byte[] Data)> moduleData)
    {
        foreach (var (b, d) in moduleData)
        {
            for (int i = 0; i + 0x20 <= d.Length; i += 8)
            {
                ulong objects = BitConverter.ToUInt64(d, i);
                if (!IsPtr(objects)) continue;
                int max = BitConverter.ToInt32(d, i + 0x10), num = BitConverter.ToInt32(d, i + 0x14);
                int maxChunks = BitConverter.ToInt32(d, i + 0x18), numChunks = BitConverter.ToInt32(d, i + 0x1C);
                if (max < 0x10000 || max > 0x8000000 || num < 0x800 || num > max) continue;
                if (maxChunks != (max + ChunkSize - 1) / ChunkSize) continue;
                if (numChunks < (num + ChunkSize - 1) / ChunkSize || numChunks > maxChunks) continue;
                int stride = DetectItemStride(objects);
                if (stride == 0) continue;
                ObjObjects = b + (ulong)i;
                Off.ItemStride = stride;
                _log($"GObjects : 0x{ObjObjects:X} ({num:N0} objets, élément 0x{stride:X})");
                return;
            }
        }
        throw new InvalidOperationException("Tableau des objets (GObjects) introuvable.");
    }

    int DetectItemStride(ulong objects)
    {
        ulong chunk0 = Mem.Ptr(objects);
        if (!IsPtr(chunk0)) return 0;
        foreach (int stride in new[] { 0x18, 0x10, 0x20, 0x28 })
        {
            int ok = 0;
            for (int i = 1; i <= 32; i++)
            {
                ulong obj = Mem.Ptr(chunk0 + (ulong)(i * stride));
                if (IsPtr(obj) && Mem.Read<int>(obj + 0xC) == i) ok++;
            }
            if (ok >= 28) return stride;
        }
        return 0;
    }

    public int ObjectCount => Mem.Read<int>(ObjObjects + 0x14);

    public ulong ObjectAt(int index)
    {
        if (index < 0) return 0;
        ulong chunk = Mem.Ptr(Mem.Ptr(ObjObjects) + (ulong)(index / ChunkSize) * 8);
        return chunk == 0 ? 0 : Mem.Ptr(chunk + (ulong)(index % ChunkSize * Off.ItemStride));
    }

    /// <summary>En-têtes de tous les objets vivants : adresse, classe, nom (index), outer.</summary>
    public IEnumerable<(ulong Obj, ulong Class, int NameIndex, int NameNumber, ulong Outer)> AllObjects()
    {
        int count = ObjectCount;
        ulong objects = Mem.Ptr(ObjObjects);
        var header = new byte[0x28];
        for (int c = 0; c * ChunkSize < count; c++)
        {
            ulong chunk = Mem.Ptr(objects + (ulong)c * 8);
            if (chunk == 0) continue;
            int n = Math.Min(ChunkSize, count - c * ChunkSize);
            var items = Mem.ReadBytes(chunk, n * Off.ItemStride);
            if (items is null) continue;
            for (int i = 0; i < n; i++)
            {
                ulong obj = BitConverter.ToUInt64(items, i * Off.ItemStride);
                if (obj == 0 || !Mem.TryRead(obj, header)) continue;
                yield return (obj, BitConverter.ToUInt64(header, 0x10), BitConverter.ToInt32(header, 0x18),
                              BitConverter.ToInt32(header, 0x1C), BitConverter.ToUInt64(header, 0x20));
            }
        }
    }

    public ulong ClassOf(ulong obj) => Mem.Ptr(obj + 0x10);
    public ulong OuterOf(ulong obj) => Mem.Ptr(obj + 0x20);

    public string NameOf(ulong obj)
    {
        if (obj == 0) return "null";
        if (_objNames.TryGetValue(obj, out var n)) return n;
        n = ReadFName(obj + 0x18);
        if (_objNames.Count < 200_000) _objNames[obj] = n;
        return n;
    }

    public string ClassNameOf(ulong obj) => obj == 0 ? "null" : NameOf(ClassOf(obj));

    public string PathOf(ulong obj)
    {
        var parts = new List<string>();
        for (ulong o = obj; o != 0 && parts.Count < 16; o = OuterOf(o)) parts.Add(NameOf(o));
        parts.Reverse();
        return string.Join('.', parts);
    }

    public string Describe(ulong obj) => obj == 0 ? "null" : $"{ClassNameOf(obj)} {NameOf(obj)} @0x{obj:X}";

    // ================================================================ types

    static readonly HashSet<string> TypeClasses =
    [
        "Class", "ScriptStruct", "BlueprintGeneratedClass", "WidgetBlueprintGeneratedClass",
        "AnimBlueprintGeneratedClass", "UserDefinedStruct", "Enum", "UserDefinedEnum",
    ];

    void IndexTypes()
    {
        var classNames = new Dictionary<ulong, string>();
        foreach (var (obj, cls, nameIdx, nameNum, _) in AllObjects())
        {
            if (!classNames.TryGetValue(cls, out var clsName)) classNames[cls] = clsName = NameOf(cls);
            if (!TypeClasses.Contains(clsName)) continue;
            var name = GetName(nameIdx);
            if (nameNum > 0) name += "_" + (nameNum - 1).ToString(Inv);
            _types.TryAdd(name, obj);
        }
        _log($"Types indexés : {_types.Count:N0}");
    }

    /// <summary>Classe, structure ou énumération par son nom court (ex. « Actor », « Vector »).</summary>
    public ulong Type(string name) => _types.TryGetValue(name, out var t) ? t : 0;

    public IEnumerable<string> TypeNames => _types.Keys;

    public ulong SuperOf(ulong type) => Mem.Ptr(type + (ulong)Off.StructSuper);

    public bool IsA(ulong cls, string className)
    {
        for (int guard = 0; IsPtr(cls) && guard < 64; cls = SuperOf(cls), guard++)
            if (NameOf(cls) == className) return true;
        return false;
    }

    public IEnumerable<ulong> Hierarchy(ulong cls)
    {
        for (int guard = 0; IsPtr(cls) && guard < 64; cls = SuperOf(cls), guard++) yield return cls;
    }

    public IEnumerable<ulong> InstancesOf(string className, bool includeDefaults = false)
    {
        var isA = new Dictionary<ulong, bool>();
        foreach (var (obj, cls, nameIdx, _, _) in AllObjects())
        {
            if (!isA.TryGetValue(cls, out var ok)) isA[cls] = ok = IsA(cls, className);
            if (!ok) continue;
            if (!includeDefaults && GetName(nameIdx).StartsWith("Default__", StringComparison.Ordinal)) continue;
            yield return obj;
        }
    }

    public IEnumerable<ulong> ObjectsWithOuter(ulong outer)
    {
        foreach (var (obj, _, _, _, o) in AllObjects())
            if (o == outer) yield return obj;
    }

    // ================================================================ réflexion

    void FindReflectionOffsets()
    {
        ulong objectCls = Type("Object"), actor = Type("Actor"), pawn = Type("Pawn");
        ulong vector = Type("Vector"), transform = Type("Transform");
        if (objectCls == 0 || actor == 0 || pawn == 0 || vector == 0 || transform == 0)
            throw new InvalidOperationException("Classes de base du moteur introuvables.");

        // UStruct::SuperStruct : Actor -> Object, Pawn -> Actor.
        for (int off = 0x28; off <= 0x80 && Off.StructSuper == 0; off += 8)
            if (Mem.Ptr(actor + (ulong)off) == objectCls && Mem.Ptr(pawn + (ulong)off) == actor) Off.StructSuper = off;
        if (Off.StructSuper == 0) throw new InvalidOperationException("Offset UStruct::SuperStruct introuvable.");

        // UStruct::ChildProperties + FField::Name/Next : Vector -> X -> Y -> Z.
        for (int cp = Off.StructSuper + 8; cp <= Off.StructSuper + 0x40 && Off.FieldNext == 0; cp += 8)
        {
            ulong x = Mem.Ptr(vector + (ulong)cp);
            if (!IsPtr(x)) continue;
            for (int nameOff = 0x10; nameOff <= 0x48 && Off.FieldNext == 0; nameOff += 4)
            {
                if (GetName(Mem.Read<int>(x + (ulong)nameOff)) != "X") continue;
                for (int nextOff = 0x10; nextOff <= 0x48; nextOff += 8)
                {
                    ulong y = Mem.Ptr(x + (ulong)nextOff);
                    if (!IsPtr(y) || GetName(Mem.Read<int>(y + (ulong)nameOff)) != "Y") continue;
                    Off.StructChildProperties = cp;
                    Off.FieldName = nameOff;
                    Off.FieldNext = nextOff;
                    break;
                }
            }
        }
        if (Off.FieldNext == 0) throw new InvalidOperationException("Offsets FField introuvables.");
        Off.StructPropertiesSize = Off.StructChildProperties + 8;

        ulong fx = Mem.Ptr(vector + (ulong)Off.StructChildProperties);
        ulong fy = Mem.Ptr(fx + (ulong)Off.FieldNext), fz = Mem.Ptr(fy + (ulong)Off.FieldNext);

        // FField::ClassPrivate -> FFieldClass dont le premier membre est le nom du type.
        for (int off = 0x8; off < Off.FieldName && Off.FieldClass == 0; off += 8)
            if (GetName(Mem.Read<int>(Mem.Ptr(fx + (ulong)off))) is "DoubleProperty" or "FloatProperty") Off.FieldClass = off;
        if (Off.FieldClass == 0) throw new InvalidOperationException("Offset FField::ClassPrivate introuvable.");

        // FProperty : Offset_Internal (X=0, Y=n, Z=2n), ElementSize (n), ArrayDim (1).
        // On saute FName (8 octets) + FField::FlagsPrivate (4 octets), qui vaut souvent 1 lui aussi.
        int start = Off.FieldName + 0xC;
        int elem = 0;
        for (int off = start; off <= start + 0x40 && Off.PropOffset == 0; off += 4)
        {
            int ox = Mem.Read<int>(fx + (ulong)off), oy = Mem.Read<int>(fy + (ulong)off), oz = Mem.Read<int>(fz + (ulong)off);
            if (ox == 0 && oy is 4 or 8 && oz == oy * 2) { Off.PropOffset = off; elem = oy; }
        }
        for (int off = start; off < Off.PropOffset && Off.PropElementSize == 0; off += 4)
            if (Mem.Read<int>(fx + (ulong)off) == elem && Mem.Read<int>(fy + (ulong)off) == elem) Off.PropElementSize = off;
        for (int off = start; off < Off.PropOffset && Off.PropArrayDim == 0; off += 4)
            if (Mem.Read<int>(fx + (ulong)off) == 1 && Mem.Read<int>(fy + (ulong)off) == 1 && off != Off.PropElementSize) Off.PropArrayDim = off;
        if (Off.PropOffset == 0 || Off.PropElementSize == 0) throw new InvalidOperationException("Offsets FProperty introuvables.");

        // Début des données propres à chaque type : FStructProperty::Struct (Transform.Translation -> Vector).
        for (ulong f = Mem.Ptr(transform + (ulong)Off.StructChildProperties); IsPtr(f) && Off.PropBase == 0; f = Mem.Ptr(f + (ulong)Off.FieldNext))
        {
            if (GetName(Mem.Read<int>(f + (ulong)Off.FieldName)) != "Translation") continue;
            for (int off = Off.PropOffset + 4; off <= Off.PropOffset + 0x60; off += 4)
                if (Mem.Ptr(f + (ulong)off) == vector) { Off.PropBase = off; break; }
        }
        if (Off.PropBase == 0) throw new InvalidOperationException("Offset des données de propriété introuvable.");

        // FArrayProperty::Inner : GameStateBase.PlayerArray est un TArray<APlayerState*>.
        Off.ArrayInner = Off.PropBase;
        var playerArray = DeclaredProperties(Type("GameStateBase")).FirstOrDefault(p => p.Name == "PlayerArray");
        if (playerArray is not null)
            foreach (int off in new[] { Off.PropBase, Off.PropBase + 8 })
                if (IsField(Mem.Ptr(playerArray.Address + (ulong)off))) { Off.ArrayInner = off; break; }
        _log("Offsets : " + Off);
    }

    public List<UProperty> DeclaredProperties(ulong type)
    {
        if (_declared.TryGetValue(type, out var list)) return list;
        list = [];
        ulong f = Mem.Ptr(type + (ulong)Off.StructChildProperties);
        for (int guard = 0; IsPtr(f) && guard < 4096; guard++, f = Mem.Ptr(f + (ulong)Off.FieldNext))
            list.Add(ReadProperty(f, type));
        _declared[type] = list;
        return list;
    }

    bool IsField(ulong f) => IsPtr(f) && IsPtr(Mem.Ptr(f + (ulong)Off.FieldClass))
                             && ReadFName(Mem.Ptr(f + (ulong)Off.FieldClass)).EndsWith("Property", StringComparison.Ordinal);

    /// <summary>Propriété décrivant les éléments d'un TArray.</summary>
    public UProperty ArrayInner(UProperty array) =>
        ReadProperty(Mem.Ptr(array.Address + (ulong)Off.ArrayInner), array.Owner);

    /// <summary>
    /// Entrées d'un TMap (FMapProperty : KeyProp, ValueProp, puis FScriptMapLayout { ValueOffset, Size, … }).
    /// Retourne l'adresse de chaque paire (clé à +0, valeur à +ValueOffset).
    /// </summary>
    public (UProperty Key, UProperty Value, int ValueOffset, List<ulong> Pairs) MapEntries(ulong mapAddress, UProperty map)
    {
        var key = ReadProperty(Mem.Ptr(map.Address + (ulong)Off.PropBase), map.Owner);
        var value = ReadProperty(Mem.Ptr(map.Address + (ulong)Off.PropBase + 8), map.Owner);
        int valueOffset = Mem.Read<int>(map.Address + (ulong)Off.PropBase + 0x10);
        // FScriptSetLayout : { HashNextIdOffset, HashIndexOffset, Size } ou { Size, … } selon la version :
        // la taille d'un élément est toujours la plus grande des trois valeurs.
        int stride = Enumerable.Range(0, 3).Max(k => Mem.Read<int>(map.Address + (ulong)Off.PropBase + 0x14 + (ulong)(k * 4)));
        var pairs = new List<ulong>();
        ulong data = Mem.Ptr(mapAddress);
        int num = Mem.Read<int>(mapAddress + 8);
        if (!IsPtr(data) || num <= 0 || num > 4096 || stride <= 0 || stride > 0x1000) return (key, value, valueOffset, pairs);

        // TSparseArray : bits d'allocation (TBitArray inline 4 x uint32, ou tableau secondaire).
        ulong secondary = Mem.Ptr(mapAddress + 0x20);
        ulong bitsAddr = IsPtr(secondary) ? secondary : mapAddress + 0x10;
        for (int i = 0; i < num; i++)
        {
            uint word = Mem.Read<uint>(bitsAddr + (ulong)(i / 32 * 4));
            if ((word & (1u << (i % 32))) != 0) pairs.Add(data + (ulong)(i * stride));
        }
        return (key, value, valueOffset, pairs);
    }

    public UProperty ReadProperty(ulong field, ulong owner)
    {
        var type = ReadFName(Mem.Ptr(field + (ulong)Off.FieldClass));
        bool isBool = type == "BoolProperty";
        return new UProperty
        {
            Address = field,
            Owner = owner,
            Name = ReadFName(field + (ulong)Off.FieldName),
            Type = type,
            Offset = Mem.Read<int>(field + (ulong)Off.PropOffset),
            ElementSize = Mem.Read<int>(field + (ulong)Off.PropElementSize),
            ArrayDim = Off.PropArrayDim == 0 ? 1 : Mem.Read<int>(field + (ulong)Off.PropArrayDim),
            Extra = Mem.Ptr(field + (ulong)Off.PropBase),
            BoolByteOffset = isBool ? Mem.Read<byte>(field + (ulong)Off.PropBase + 1) : (byte)0,
            BoolFieldMask = isBool ? Mem.Read<byte>(field + (ulong)Off.PropBase + 3) : (byte)0,
        };
    }

    public IEnumerable<UProperty> PropertiesOf(ulong type)
    {
        foreach (var t in Hierarchy(type))
            foreach (var p in DeclaredProperties(t))
                yield return p;
    }

    public UProperty? FindProperty(ulong type, string name)
    {
        if (_lookup.TryGetValue((type, name), out var p)) return p;
        p = PropertiesOf(type).FirstOrDefault(x => x.Name == name);
        _lookup[(type, name)] = p;
        return p;
    }

    public int StructSize(ulong type) => Mem.Read<int>(type + (ulong)Off.StructPropertiesSize);

    // ================================================================ valeurs

    /// <summary>Pointeur objet stocké dans une propriété (gère les pointeurs faibles).</summary>
    public ulong ReadObjectRef(ulong address, string type)
    {
        if (type == "WeakObjectProperty")
        {
            int index = Mem.Read<int>(address);
            return index > 0 ? ObjectAt(index) : 0;
        }
        return Mem.Ptr(address);
    }

    public ulong GetObject(ulong obj, string propName)
    {
        if (!IsPtr(obj)) return 0;
        var p = FindProperty(ClassOf(obj), propName);
        if (p is null || !(p.IsObjectRef || p.Type == "WeakObjectProperty")) return 0;
        ulong v = ReadObjectRef(obj + (ulong)p.Offset, p.Type);
        return IsPtr(v) ? v : 0;
    }

    /// <summary>
    /// Résout un chemin « Prop.SousProp[2].Champ » depuis un objet.
    /// Retourne l'adresse du conteneur (objet ou structure) et la propriété finale.
    /// </summary>
    public (ulong Container, UProperty Prop)? Resolve(ulong obj, string path)
    {
        if (!IsPtr(obj)) return null;
        ulong container = obj, type = ClassOf(obj);
        var segs = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segs.Length; i++)
        {
            var seg = segs[i];
            int index = -1;
            int br = seg.IndexOf('[');
            if (br > 0 && seg.EndsWith(']') && int.TryParse(seg[(br + 1)..^1], out var idx)) { index = idx; seg = seg[..br]; }

            var p = FindProperty(type, seg);
            if (p is null) return null;
            bool last = i == segs.Length - 1;
            ulong addr = container + (ulong)p.Offset;

            if (index >= 0 && p.Type == "ArrayProperty")
            {
                ulong data = Mem.Ptr(addr);
                int num = Mem.Read<int>(addr + 8);
                if (index >= num || !IsPtr(data)) return null;
                var inner = ArrayInner(p);
                addr = data + (ulong)(index * inner.ElementSize);
                if (last) return (addr, inner);
                p = inner;
            }
            else if (index >= 0)
            {
                addr += (ulong)(index * p.ElementSize);   // tableau C fixe (ArrayDim > 1)
                if (last) return (addr - (ulong)p.Offset, p);
            }
            else if (last) return (container, p);

            if (p.IsObjectRef || p.Type == "WeakObjectProperty")
            {
                container = ReadObjectRef(addr, p.Type);
                if (!IsPtr(container)) return null;
                type = ClassOf(container);
            }
            else if (p.Type == "StructProperty")
            {
                container = addr;
                type = p.Extra;
            }
            else return null;
        }
        return null;
    }

    public string FormatValue(ulong container, UProperty p)
    {
        ulong a = container + (ulong)p.Offset;
        if (p.IsObjectRef || p.Type == "WeakObjectProperty")
        {
            ulong o = ReadObjectRef(a, p.Type);
            return IsPtr(o) ? Describe(o) : "null";
        }
        switch (p.Type)
        {
            case "FloatProperty": return Mem.Read<float>(a).ToString("0.####", Inv);
            case "DoubleProperty": return Mem.Read<double>(a).ToString("0.####", Inv);
            case "IntProperty": return Mem.Read<int>(a).ToString(Inv);
            case "UInt32Property": return Mem.Read<uint>(a).ToString(Inv);
            case "Int64Property": return Mem.Read<long>(a).ToString(Inv);
            case "UInt64Property": return Mem.Read<ulong>(a).ToString(Inv);
            case "Int16Property": return Mem.Read<short>(a).ToString(Inv);
            case "UInt16Property": return Mem.Read<ushort>(a).ToString(Inv);
            case "Int8Property": return Mem.Read<sbyte>(a).ToString(Inv);
            case "ByteProperty": return Mem.Read<byte>(a).ToString(Inv);
            case "EnumProperty": return (p.ElementSize == 1 ? Mem.Read<byte>(a) : Mem.Read<int>(a)).ToString(Inv);
            case "BoolProperty":
                return ((Mem.Read<byte>(a + p.BoolByteOffset) & (p.BoolFieldMask == 0 ? 0xFF : p.BoolFieldMask)) != 0) ? "true" : "false";
            case "NameProperty": return ReadFName(a);
            case "StrProperty":
            {
                ulong data = Mem.Ptr(a);
                int num = Mem.Read<int>(a + 8);
                return num is > 0 and < 4096 ? "\"" + Mem.ReadUtf16(data, num - 1) + "\"" : "\"\"";
            }
            case "ArrayProperty": return $"[{Mem.Read<int>(a + 8)}] {InnerTypeName(p)}";
            case "StructProperty": return "{" + NameOf(p.Extra) + "}";
            default: return "…";
        }
    }

    public string InnerTypeName(UProperty array)
    {
        var inner = ArrayInner(array);
        return inner.Type == "StructProperty" ? NameOf(inner.Extra) : inner.IsObjectRef ? "Object" : inner.Type;
    }

    public bool WriteValue(ulong container, UProperty p, string text)
    {
        ulong a = container + (ulong)p.Offset;
        switch (p.Type)
        {
            case "FloatProperty": return float.TryParse(text, NumberStyles.Float, Inv, out var f) && Mem.Write(a, f);
            case "DoubleProperty": return double.TryParse(text, NumberStyles.Float, Inv, out var d) && Mem.Write(a, d);
            case "IntProperty": return int.TryParse(text, NumberStyles.Integer, Inv, out var i) && Mem.Write(a, i);
            case "UInt32Property": return uint.TryParse(text, NumberStyles.Integer, Inv, out var u) && Mem.Write(a, u);
            case "Int64Property": return long.TryParse(text, NumberStyles.Integer, Inv, out var l) && Mem.Write(a, l);
            case "ByteProperty":
            case "EnumProperty" when p.ElementSize == 1:
                return byte.TryParse(text, NumberStyles.Integer, Inv, out var b) && Mem.Write(a, b);
            case "BoolProperty":
            {
                if (!bool.TryParse(text, out var v)) return false;
                byte mask = p.BoolFieldMask == 0 ? (byte)0xFF : p.BoolFieldMask;
                byte cur = Mem.Read<byte>(a + p.BoolByteOffset);
                return Mem.Write(a + p.BoolByteOffset, v ? (byte)(cur | mask) : (byte)(cur & ~mask));
            }
            default: return false;
        }
    }
}
