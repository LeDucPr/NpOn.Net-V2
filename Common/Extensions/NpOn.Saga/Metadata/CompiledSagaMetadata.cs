using System.Buffers;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.HandleFlow.Attributes;

namespace Common.Extensions.NpOn.Saga;

/// <summary>
/// Cold-path compiled metadata and 5 specialized Dynamic IL Emit delegates for a <see cref="BaseDomain"/> entity.
/// Inspects public properties and non-compiler-generated public instance fields strictly once per type,
/// with zero hot-path reflection, strict IL evaluation stack balance, and <see cref="ArrayPool{T}.Shared"/> support.
/// </summary>
public sealed class CompiledSagaMetadata
{
    private static readonly ConcurrentDictionary<Type, CompiledSagaMetadata> Cache = new();

    private static readonly MethodInfo DictSetItemMethod =
        typeof(Dictionary<string, object?>).GetMethod("set_Item", [typeof(string), typeof(object)])!;

    private static readonly MethodInfo ApplyMaskRawMethod =
        typeof(CompiledSagaMetadata).GetMethod(nameof(ApplyMaskRaw), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo RecordDeltaMethod =
        typeof(CompiledSagaMetadata).GetMethod(nameof(RecordDelta), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ByteArraySequenceEqualMethod =
        typeof(CompiledSagaMetadata).GetMethod(nameof(ByteArraySequenceEqual), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ReadOnlyMemoryByteSequenceEqualMethod =
        typeof(CompiledSagaMetadata).GetMethod(nameof(ReadOnlyMemoryByteSequenceEqual), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ArraySequenceEqualGenericMethod =
        typeof(CompiledSagaMetadata).GetMethod(nameof(ArraySequenceEqualGeneric), BindingFlags.NonPublic | BindingFlags.Static)!;

    public Type DomainType { get; }
    public string TableName { get; }
    public string QualifiedTableName { get; }
    public string PrimaryKeyColumn { get; }
    public bool IsSagaEnabled { get; }
    public bool AutoOcc { get; }
    public bool EmitOutboxByDefault { get; }
    public bool EmitAuditByDefault { get; }
    public string? OutboxEventPrefix { get; }
    public bool HasVersionMember { get; }
    public string VersionColumn { get; }
    public bool IsUuidVersion { get; }
    public bool HasUnboxedNumericVersion => _unboxedNumericVersionGetter != null;

    public IReadOnlyList<SagaColumnDescriptor> Columns { get; }
    public IReadOnlyList<SagaColumnDescriptor> NonIgnoredColumns { get; }
    public IReadOnlyDictionary<string, SagaColumnDescriptor> ColumnsByName { get; }
    public IReadOnlyDictionary<string, string> PropertyToFieldMap { get; }

    private readonly Func<object, object?> _pkGetter;
    private readonly Func<object, object?>? _versionTokenGetter;
    private readonly Func<object, long>? _unboxedNumericVersionGetter;
    private readonly Action<object, object?[]> _pooledRowExtractor;
    private readonly Action<object, object, List<SagaFieldDelta>> _deltaExtractor;
    private readonly Action<object, Dictionary<string, object?>> _maskedSnapshotExtractor;

    private CompiledSagaMetadata(
        Type domainType,
        string tableName,
        string qualifiedTableName,
        string primaryKeyColumn,
        bool isSagaEnabled,
        bool autoOcc,
        bool emitOutboxByDefault,
        bool emitAuditByDefault,
        string? outboxEventPrefix,
        bool hasVersionMember,
        string versionColumn,
        bool isUuidVersion,
        IReadOnlyList<SagaColumnDescriptor> columns,
        IReadOnlyList<SagaColumnDescriptor> nonIgnoredColumns,
        IReadOnlyDictionary<string, SagaColumnDescriptor> columnsByName,
        IReadOnlyDictionary<string, string> propertyToFieldMap,
        Func<object, object?> pkGetter,
        Func<object, object?>? versionTokenGetter,
        Func<object, long>? unboxedNumericVersionGetter,
        Action<object, object?[]> pooledRowExtractor,
        Action<object, object, List<SagaFieldDelta>> deltaExtractor,
        Action<object, Dictionary<string, object?>> maskedSnapshotExtractor)
    {
        DomainType = domainType;
        TableName = tableName;
        QualifiedTableName = qualifiedTableName;
        PrimaryKeyColumn = primaryKeyColumn;
        IsSagaEnabled = isSagaEnabled;
        AutoOcc = autoOcc;
        EmitOutboxByDefault = emitOutboxByDefault;
        EmitAuditByDefault = emitAuditByDefault;
        OutboxEventPrefix = outboxEventPrefix;
        HasVersionMember = hasVersionMember;
        VersionColumn = versionColumn;
        IsUuidVersion = isUuidVersion;
        Columns = columns;
        NonIgnoredColumns = nonIgnoredColumns;
        ColumnsByName = columnsByName;
        PropertyToFieldMap = propertyToFieldMap;
        _pkGetter = pkGetter;
        _versionTokenGetter = versionTokenGetter;
        _unboxedNumericVersionGetter = unboxedNumericVersionGetter;
        _pooledRowExtractor = pooledRowExtractor;
        _deltaExtractor = deltaExtractor;
        _maskedSnapshotExtractor = maskedSnapshotExtractor;
    }

    public static CompiledSagaMetadata Resolve<TDomain>() where TDomain : BaseDomain =>
        Resolve(typeof(TDomain));

    public static CompiledSagaMetadata Resolve(Type domainType)
    {
        ArgumentNullException.ThrowIfNull(domainType);
        return Cache.GetOrAdd(domainType, Build);
    }

    public object? GetPrimaryKeyValue(object domain)
    {
        ArgumentNullException.ThrowIfNull(domain);
        return _pkGetter(domain);
    }

    public string GetEntityKeyString(object domain)
    {
        object? pk = GetPrimaryKeyValue(domain);
        return pk switch
        {
            null => string.Empty,
            Guid g => g.ToString("D"),
            _ => pk.ToString() ?? string.Empty
        };
    }

    public object? GetVersionToken(object domain)
    {
        ArgumentNullException.ThrowIfNull(domain);
        if (_versionTokenGetter == null)
            return null;
        return _versionTokenGetter(domain);
    }

    public long? GetBigIntVersion(object domain)
    {
        if (!HasVersionMember || IsUuidVersion || _versionTokenGetter == null)
            return null;

        object? raw = _versionTokenGetter(domain);
        return raw switch
        {
            null => null,
            long l => l,
            int i => i,
            short s => s,
            _ => Convert.ToInt64(raw)
        };
    }

    public long GetUnboxedNumericVersion(object domain)
    {
        ArgumentNullException.ThrowIfNull(domain);
        if (_unboxedNumericVersionGetter == null)
        {
            throw new NotSupportedException(
                $"Domain type '{DomainType.FullName}' does not have a non-nullable numeric [SagaVersion] member (long, int, or short).");
        }
        return _unboxedNumericVersionGetter(domain);
    }

    public Guid? GetUuidVersion(object domain)
    {
        if (!HasVersionMember || !IsUuidVersion || _versionTokenGetter == null)
            return null;

        object? raw = _versionTokenGetter(domain);
        return raw switch
        {
            Guid g when g != Guid.Empty => g,
            _ => null
        };
    }

    /// <summary>
    /// Delegate 1: Extracts all mapped column values directly into a caller-rented <see cref="ArrayPool{T}.Shared"/> buffer.
    /// Enum and Nullable&lt;Enum&gt; members are boxed as their underlying integer primitive.
    /// </summary>
    public void ExtractPooledRow(object domain, object?[] destinationBuffer)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(destinationBuffer);
        if (destinationBuffer.Length < Columns.Count)
        {
            throw new ArgumentException(
                $"Destination buffer length ({destinationBuffer.Length}) is smaller than column count ({Columns.Count}).",
                nameof(destinationBuffer));
        }

        _pooledRowExtractor(domain, destinationBuffer);
    }

    /// <summary>
    /// Delegate 2: Extracts column-level deltas between two domain instances via IL-emitted comparisons
    /// (with structural SequenceEqual for arrays/ReadOnlyMemory&lt;byte&gt;, skipping [SagaIgnore], enforcing [SagaMask]).
    /// </summary>
    public void ExtractDeltas(object oldDomain, object newDomain, List<SagaFieldDelta> destination)
    {
        ArgumentNullException.ThrowIfNull(oldDomain);
        ArgumentNullException.ThrowIfNull(newDomain);
        ArgumentNullException.ThrowIfNull(destination);
        _deltaExtractor(oldDomain, newDomain, destination);
    }

    /// <summary>
    /// Delegate 3: Populates a dictionary with non-[SagaIgnore] columns and deterministic [SagaMask] transforms.
    /// </summary>
    public void ExtractMaskedSnapshot(object domain, Dictionary<string, object?> destination)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(destination);
        _maskedSnapshotExtractor(domain, destination);
    }

    public Dictionary<string, object?> ExtractSnapshot(object domain, IReadOnlyList<ISagaFieldPlugin>? plugins = null)
    {
        var snapshot = new Dictionary<string, object?>(NonIgnoredColumns.Count, StringComparer.Ordinal);
        ExtractMaskedSnapshot(domain, snapshot);

        if (plugins is { Count: > 0 })
        {
            for (int i = 0; i < NonIgnoredColumns.Count; i++)
            {
                var descriptor = NonIgnoredColumns[i];
                if (!snapshot.TryGetValue(descriptor.ColumnName, out var currentVal))
                    continue;

                for (int p = 0; p < plugins.Count; p++)
                {
                    var plugin = plugins[p];
                    if (plugin.CanHandle(descriptor))
                    {
                        currentVal = plugin.Transform(descriptor, currentVal);
                    }
                }
                snapshot[descriptor.ColumnName] = currentVal;
            }
        }

        return snapshot;
    }

    public string ExtractSnapshotJson(object domain, IReadOnlyList<ISagaFieldPlugin>? plugins = null) =>
        JsonMode.ToJson(ExtractSnapshot(domain, plugins));

    private static CompiledSagaMetadata Build(Type domainType)
    {
        string? rawTable = ResolveRawTableName(domainType);
        if (string.IsNullOrWhiteSpace(rawTable))
        {
            throw new InvalidOperationException(
                $"Domain type '{domainType.FullName}' is missing a [TableLoader(\"...\")] attribute required for Saga.");
        }

        string trimmedTable = rawTable.Trim();
        string qualifiedTable = trimmedTable.Contains('.') ? trimmedTable : $"public.{trimmedTable}";
        string canonicalTable = trimmedTable.Contains('.')
            ? trimmedTable[(trimmedTable.LastIndexOf('.') + 1)..]
            : trimmedTable;
        SqlIdentifierValidator.EnsureValidQualifiedIdentifier(qualifiedTable, nameof(qualifiedTable));

        var sagaAttr = domainType.GetCustomAttribute<SagaAttribute>(inherit: true);
        var outboxAttr = domainType.GetCustomAttribute<SagaOutboxAttribute>(inherit: true);
        bool isSagaEnabled = sagaAttr != null || typeof(ISagaDomain).IsAssignableFrom(domainType);
        bool autoOcc = sagaAttr?.AutoOcc ?? true;
        bool emitOutboxByDefault = sagaAttr?.EmitOutboxByDefault ?? true;
        bool emitAuditByDefault = sagaAttr?.EmitAuditByDefault ?? true;
        string? outboxPrefix = string.IsNullOrWhiteSpace(outboxAttr?.EventPrefix) ? null : outboxAttr.EventPrefix;

        var discoveredMembers = CollectPublicMembers(domainType);
        var columns = new List<SagaColumnDescriptor>(discoveredMembers.Count);
        var nonIgnoredColumns = new List<SagaColumnDescriptor>(discoveredMembers.Count);
        var columnsByName = new Dictionary<string, SagaColumnDescriptor>(discoveredMembers.Count, StringComparer.OrdinalIgnoreCase);
        var propertyToFieldMap = new Dictionary<string, string>(discoveredMembers.Count, StringComparer.Ordinal);
        var memberInfosByColumn = new Dictionary<string, MemberInfo>(discoveredMembers.Count, StringComparer.OrdinalIgnoreCase);

        string? guidPkColumn = null;
        MemberInfo? guidPkMember = null;
        Type? guidPkType = null;
        string? firstPkColumn = null;
        MemberInfo? firstPkMember = null;
        Type? firstPkType = null;

        string versionColumn = "version_id";
        MemberInfo? versionMember = null;
        Type? versionMemberType = null;
        bool isUuidVersion = typeof(ISagaUuidVersionedDomain).IsAssignableFrom(domainType);

        var seenColumnNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (member, memberType, isField) in discoveredMembers)
        {
            var fieldAttr = member.GetCustomAttribute<FieldAttribute>(inherit: true);
            var pkAttr = member.GetCustomAttribute<PkAttribute>(inherit: true);
            var versionAttr = member.GetCustomAttribute<SagaVersionAttribute>(inherit: true);
            bool isSagaIgnored = member.GetCustomAttribute<SagaIgnoreAttribute>(inherit: true) != null;
            var maskAttr = member.GetCustomAttribute<SagaMaskAttribute>(inherit: true);
            var mergeRuleAttr = member.GetCustomAttribute<SagaMergeRuleAttribute>(inherit: true);

            string? colName = null;
            if (fieldAttr != null && !string.IsNullOrWhiteSpace(fieldAttr.FieldName))
            {
                colName = fieldAttr.FieldName.Trim();
            }
            else if (versionAttr != null)
            {
                colName = versionAttr.ColumnName;
            }
            else if (pkAttr != null && !string.IsNullOrWhiteSpace(pkAttr.PrimaryKeyName))
            {
                colName = pkAttr.PrimaryKeyName.Trim();
            }

            if (string.IsNullOrWhiteSpace(colName))
                continue;

            SqlIdentifierValidator.EnsureValidIdentifier(colName, member.Name);

            bool isPk = pkAttr != null && !string.IsNullOrWhiteSpace(pkAttr.PrimaryKeyName);
            bool isVersion = versionAttr != null;

            if (isPk)
            {
                string pkCol = pkAttr!.PrimaryKeyName!.Trim();
                SqlIdentifierValidator.EnsureValidIdentifier(pkCol, member.Name);
                if (firstPkColumn == null)
                {
                    firstPkColumn = pkCol;
                    firstPkMember = member;
                    firstPkType = memberType;
                }

                Type unwrapped = Nullable.GetUnderlyingType(memberType) ?? memberType;
                if (guidPkColumn == null && unwrapped == typeof(Guid))
                {
                    guidPkColumn = pkCol;
                    guidPkMember = member;
                    guidPkType = memberType;
                }
            }

            if (isVersion)
            {
                versionColumn = versionAttr!.ColumnName;
                SqlIdentifierValidator.EnsureValidIdentifier(versionColumn, member.Name);
                versionMember = member;
                versionMemberType = memberType;
                Type unwrappedVer = Nullable.GetUnderlyingType(memberType) ?? memberType;
                isUuidVersion = unwrappedVer == typeof(Guid);
            }

            if (!seenColumnNames.Add(colName))
                continue;

            propertyToFieldMap[member.Name] = colName;
            memberInfosByColumn[colName] = member;

            var descriptor = new SagaColumnDescriptor(
                ColumnName: colName,
                MemberName: member.Name,
                MemberType: memberType,
                IsPrimaryKey: isPk,
                IsVersion: isVersion,
                IsIgnored: isSagaIgnored,
                MaskMode: maskAttr?.MaskMode ?? ESagaMaskMode.None,
                MergeRule: mergeRuleAttr?.Rule ?? ESagaMergeRule.Overwrite,
                IsField: isField);

            columns.Add(descriptor);
            columnsByName[colName] = descriptor;
            if (!isSagaIgnored)
            {
                nonIgnoredColumns.Add(descriptor);
            }
        }

        // Auto-detect [Field("version_id")] Guid VersionId when [SagaVersion] was omitted
        if (versionMember == null && columnsByName.TryGetValue("version_id", out var autoVerDesc))
        {
            Type unwrappedAutoVer = Nullable.GetUnderlyingType(autoVerDesc.MemberType) ?? autoVerDesc.MemberType;
            if (unwrappedAutoVer == typeof(Guid) || unwrappedAutoVer == typeof(long))
            {
                versionMember = memberInfosByColumn[autoVerDesc.ColumnName];
                versionMemberType = autoVerDesc.MemberType;
                versionColumn = autoVerDesc.ColumnName;
                isUuidVersion = unwrappedAutoVer == typeof(Guid);

                var updatedDescriptor = autoVerDesc with { IsVersion = true };
                int idx = columns.IndexOf(autoVerDesc);
                if (idx >= 0) columns[idx] = updatedDescriptor;
                int nonIgnIdx = nonIgnoredColumns.IndexOf(autoVerDesc);
                if (nonIgnIdx >= 0) nonIgnoredColumns[nonIgnIdx] = updatedDescriptor;
                columnsByName[autoVerDesc.ColumnName] = updatedDescriptor;
            }
        }

        string? resolvedPkCol = guidPkColumn ?? firstPkColumn;
        MemberInfo? resolvedPkMember = guidPkMember ?? firstPkMember;
        Type? resolvedPkType = guidPkType ?? firstPkType;
        if (string.IsNullOrWhiteSpace(resolvedPkCol) || resolvedPkMember == null || resolvedPkType == null)
        {
            throw new InvalidOperationException(
                $"Domain type '{domainType.FullName}' is missing a [Pk(\"...\")] attribute required for Saga.");
        }

        var pkGetter = EmitBoxedMemberGetter(domainType, resolvedPkMember, resolvedPkType);

        Func<object, object?>? versionTokenGetter = null;
        Func<object, long>? unboxedNumericVersionGetter = null;
        bool hasVersionMember = versionMember != null && versionMemberType != null;

        if (hasVersionMember)
        {
            // Validates supported [SagaVersion] types on cold path and throws NotSupportedException immediately
            versionTokenGetter = EmitVersionTokenGetter(domainType, versionMember!, versionMemberType!);
            if (IsNonNullableNumericVersionType(versionMemberType!))
            {
                unboxedNumericVersionGetter = EmitUnboxedNumericVersionGetter(domainType, versionMember!, versionMemberType!);
            }
        }

        var compiledMembers = new List<(SagaColumnDescriptor Descriptor, MemberInfo Member)>(columns.Count);
        for (int i = 0; i < columns.Count; i++)
        {
            compiledMembers.Add((columns[i], memberInfosByColumn[columns[i].ColumnName]));
        }

        var pooledRowExtractor = EmitPooledRowExtractor(domainType, compiledMembers);
        var deltaExtractor = EmitDeltaExtractor(domainType, compiledMembers);
        var maskedSnapshotExtractor = EmitMaskedSnapshotExtractor(domainType, compiledMembers);

        return new CompiledSagaMetadata(
            domainType,
            canonicalTable,
            qualifiedTable,
            resolvedPkCol,
            isSagaEnabled,
            autoOcc,
            emitOutboxByDefault,
            emitAuditByDefault,
            outboxPrefix,
            hasVersionMember,
            versionColumn,
            isUuidVersion,
            columns,
            nonIgnoredColumns,
            columnsByName,
            propertyToFieldMap,
            pkGetter,
            versionTokenGetter,
            unboxedNumericVersionGetter,
            pooledRowExtractor,
            deltaExtractor,
            maskedSnapshotExtractor);
    }

    private static string? ResolveRawTableName(Type domainType)
    {
        string? rawTable = domainType.GetCustomAttribute<TableLoaderAttribute>(inherit: true)?.TableName;
        if (!string.IsNullOrWhiteSpace(rawTable))
            return rawTable;

        foreach (var attr in domainType.GetCustomAttributes(inherit: true))
        {
            var attrType = attr.GetType();
            if (string.Equals(attrType.Name, "TableLoaderAttribute", StringComparison.Ordinal) ||
                attrType.Name.StartsWith("TableLoaderAttribute`", StringComparison.Ordinal))
            {
                var prop = attrType.GetProperty("TableName", BindingFlags.Public | BindingFlags.Instance);
                if (prop?.PropertyType == typeof(string) && prop.GetValue(attr) is string name && !string.IsNullOrWhiteSpace(name))
                    return name;
            }
        }

        return null;
    }

    private static List<(MemberInfo Member, Type MemberType, bool IsField)> CollectPublicMembers(Type domainType)
    {
        var list = new List<(MemberInfo, Type, bool)>();

        foreach (var prop in domainType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetMethod == null || prop.GetIndexParameters().Length > 0)
                continue;
            list.Add((prop, prop.PropertyType, false));
        }

        foreach (var field in domainType.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.IsStatic || field.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                continue;
            list.Add((field, field.FieldType, true));
        }

        return list;
    }

    public static bool IsSupportedVersionType(Type type) =>
        type == typeof(long)
        || type == typeof(int)
        || type == typeof(short)
        || type == typeof(long?)
        || type == typeof(int?)
        || type == typeof(short?)
        || type == typeof(Guid)
        || type == typeof(Guid?);

    public static bool IsNonNullableNumericVersionType(Type type) =>
        type == typeof(long) || type == typeof(int) || type == typeof(short);

    /// <summary>
    /// Delegate 1: Emits <c>Action&lt;object, object?[]&gt;</c> writing all columns directly into a pooled array.
    /// </summary>
    public static Action<object, object?[]> EmitPooledRowExtractor(
        Type domainType,
        IReadOnlyList<(SagaColumnDescriptor Descriptor, MemberInfo Member)> members)
    {
        var dm = new DynamicMethod(
            $"SagaPooledRow_{domainType.Name}_{Guid.NewGuid():N}",
            typeof(void),
            [typeof(object), typeof(object?[])],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        LocalBuilder typedLocal = il.DeclareLocal(domainType);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        il.Emit(OpCodes.Stloc, typedLocal);

        for (int i = 0; i < members.Count; i++)
        {
            var (desc, member) = members[i];
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldloc, typedLocal);
            EmitMemberLoad(il, domainType, member);
            EmitBoxValueForPool(il, desc.MemberType);
            il.Emit(OpCodes.Stelem_Ref);
        }

        il.Emit(OpCodes.Ret);
        return (Action<object, object?[]>)dm.CreateDelegate(typeof(Action<object, object?[]>));
    }

    /// <summary>
    /// Delegate 2: Emits <c>Action&lt;object, object, List&lt;SagaFieldDelta&gt;&gt;</c> comparing non-ignored members
    /// with structural <c>SequenceEqual</c> for arrays and <c>ReadOnlyMemory&lt;byte&gt;</c>.
    /// </summary>
    public static Action<object, object, List<SagaFieldDelta>> EmitDeltaExtractor(
        Type domainType,
        IReadOnlyList<(SagaColumnDescriptor Descriptor, MemberInfo Member)> members)
    {
        var dm = new DynamicMethod(
            $"SagaDelta_{domainType.Name}_{Guid.NewGuid():N}",
            typeof(void),
            [typeof(object), typeof(object), typeof(List<SagaFieldDelta>)],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        LocalBuilder oldTyped = il.DeclareLocal(domainType);
        LocalBuilder newTyped = il.DeclareLocal(domainType);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        il.Emit(OpCodes.Stloc, oldTyped);

        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Castclass, domainType);
        il.Emit(OpCodes.Stloc, newTyped);

        for (int i = 0; i < members.Count; i++)
        {
            var (desc, member) = members[i];
            if (desc.IsIgnored)
                continue;

            Type memberType = desc.MemberType;
            LocalBuilder oldValLocal = il.DeclareLocal(memberType);
            LocalBuilder newValLocal = il.DeclareLocal(memberType);
            Label unchangedLabel = il.DefineLabel();

            il.Emit(OpCodes.Ldloc, oldTyped);
            EmitMemberLoad(il, domainType, member);
            il.Emit(OpCodes.Stloc, oldValLocal);

            il.Emit(OpCodes.Ldloc, newTyped);
            EmitMemberLoad(il, domainType, member);
            il.Emit(OpCodes.Stloc, newValLocal);

            if (memberType == typeof(byte[]))
            {
                il.Emit(OpCodes.Ldloc, oldValLocal);
                il.Emit(OpCodes.Ldloc, newValLocal);
                il.Emit(OpCodes.Call, ByteArraySequenceEqualMethod);
                il.Emit(OpCodes.Brtrue, unchangedLabel);
            }
            else if (memberType == typeof(ReadOnlyMemory<byte>))
            {
                il.Emit(OpCodes.Ldloc, oldValLocal);
                il.Emit(OpCodes.Ldloc, newValLocal);
                il.Emit(OpCodes.Call, ReadOnlyMemoryByteSequenceEqualMethod);
                il.Emit(OpCodes.Brtrue, unchangedLabel);
            }
            else if (memberType.IsArray && memberType.GetArrayRank() == 1)
            {
                Type elemType = memberType.GetElementType()!;
                MethodInfo typedSeqEq = ArraySequenceEqualGenericMethod.MakeGenericMethod(elemType);
                il.Emit(OpCodes.Ldloc, oldValLocal);
                il.Emit(OpCodes.Ldloc, newValLocal);
                il.Emit(OpCodes.Call, typedSeqEq);
                il.Emit(OpCodes.Brtrue, unchangedLabel);
            }
            else
            {
                Type eqComparerType = typeof(EqualityComparer<>).MakeGenericType(memberType);
                MethodInfo getDefault = eqComparerType.GetProperty(nameof(EqualityComparer<object>.Default),
                    BindingFlags.Public | BindingFlags.Static)!.GetGetMethod()!;
                MethodInfo equalsMethod = eqComparerType.GetMethod(nameof(EqualityComparer<object>.Equals),
                    [memberType, memberType])!;

                il.Emit(OpCodes.Call, getDefault);
                il.Emit(OpCodes.Ldloc, oldValLocal);
                il.Emit(OpCodes.Ldloc, newValLocal);
                il.Emit(OpCodes.Callvirt, equalsMethod);
                il.Emit(OpCodes.Brtrue, unchangedLabel);
            }

            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldstr, desc.ColumnName);
            il.Emit(OpCodes.Ldloc, oldValLocal);
            EmitBoxValueForPool(il, memberType);
            il.Emit(OpCodes.Ldloc, newValLocal);
            EmitBoxValueForPool(il, memberType);
            il.Emit(OpCodes.Ldc_I4, (int)desc.MaskMode);
            il.Emit(OpCodes.Call, RecordDeltaMethod);

            il.MarkLabel(unchangedLabel);
        }

        il.Emit(OpCodes.Ret);
        return (Action<object, object, List<SagaFieldDelta>>)dm.CreateDelegate(typeof(Action<object, object, List<SagaFieldDelta>>));
    }

    /// <summary>
    /// Delegate 3: Emits <c>Action&lt;object, Dictionary&lt;string, object?&gt;&gt;</c> filtering <c>[SagaIgnore]</c>
    /// and applying <c>[SagaMask]</c> deterministically without runtime reflection.
    /// </summary>
    public static Action<object, Dictionary<string, object?>> EmitMaskedSnapshotExtractor(
        Type domainType,
        IReadOnlyList<(SagaColumnDescriptor Descriptor, MemberInfo Member)> members)
    {
        var dm = new DynamicMethod(
            $"SagaMaskedSnap_{domainType.Name}_{Guid.NewGuid():N}",
            typeof(void),
            [typeof(object), typeof(Dictionary<string, object?>)],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        LocalBuilder typedLocal = il.DeclareLocal(domainType);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        il.Emit(OpCodes.Stloc, typedLocal);

        for (int i = 0; i < members.Count; i++)
        {
            var (desc, member) = members[i];
            if (desc.IsIgnored)
                continue;

            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldstr, desc.ColumnName);
            il.Emit(OpCodes.Ldloc, typedLocal);
            EmitMemberLoad(il, domainType, member);
            EmitBoxValueForPool(il, desc.MemberType);

            if (desc.MaskMode != ESagaMaskMode.None)
            {
                il.Emit(OpCodes.Ldc_I4, (int)desc.MaskMode);
                il.Emit(OpCodes.Call, ApplyMaskRawMethod);
            }

            il.Emit(OpCodes.Callvirt, DictSetItemMethod);
        }

        il.Emit(OpCodes.Ret);
        return (Action<object, Dictionary<string, object?>>)dm.CreateDelegate(typeof(Action<object, Dictionary<string, object?>>));
    }

    /// <summary>
    /// Delegate 4: Emits <c>Func&lt;object, object?&gt;</c> validating <c>[SagaVersion]</c> types at compile time
    /// and throwing <see cref="NotSupportedException"/> on unsupported types (e.g. <c>string</c>).
    /// </summary>
    public static Func<object, object?> EmitVersionTokenGetter(
        Type domainType,
        MemberInfo member,
        Type memberType)
    {
        if (!IsSupportedVersionType(memberType))
        {
            throw new NotSupportedException(
                $"[SagaVersion] member '{domainType.Name}.{member.Name}' has unsupported type '{memberType.FullName}'. " +
                "Supported types are long, int, short, Guid, and their Nullable<T> counterparts.");
        }

        var dm = new DynamicMethod(
            $"SagaVerToken_{domainType.Name}_{member.Name}_{Guid.NewGuid():N}",
            typeof(object),
            [typeof(object)],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        EmitMemberLoad(il, domainType, member);

        Type? nullableUnderlying = Nullable.GetUnderlyingType(memberType);
        if (nullableUnderlying != null)
        {
            LocalBuilder nullableLocal = il.DeclareLocal(memberType);
            Label isNullLabel = il.DefineLabel();

            il.Emit(OpCodes.Stloc, nullableLocal);
            il.Emit(OpCodes.Ldloca, nullableLocal);
            il.Emit(OpCodes.Call, memberType.GetProperty("HasValue")!.GetGetMethod()!);
            il.Emit(OpCodes.Brfalse_S, isNullLabel);

            il.Emit(OpCodes.Ldloca, nullableLocal);
            il.Emit(OpCodes.Call, memberType.GetProperty("Value")!.GetGetMethod()!);
            if (nullableUnderlying == typeof(Guid))
            {
                il.Emit(OpCodes.Box, typeof(Guid));
            }
            else
            {
                if (nullableUnderlying != typeof(long))
                    il.Emit(OpCodes.Conv_I8);
                il.Emit(OpCodes.Box, typeof(long));
            }
            il.Emit(OpCodes.Ret);

            il.MarkLabel(isNullLabel);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
        }
        else if (memberType == typeof(Guid))
        {
            il.Emit(OpCodes.Box, typeof(Guid));
            il.Emit(OpCodes.Ret);
        }
        else
        {
            if (memberType != typeof(long))
                il.Emit(OpCodes.Conv_I8);
            il.Emit(OpCodes.Box, typeof(long));
            il.Emit(OpCodes.Ret);
        }

        return (Func<object, object?>)dm.CreateDelegate(typeof(Func<object, object?>));
    }

    /// <summary>
    /// Delegate 5: Emits zero-allocation <c>Func&lt;object, long&gt;</c> for non-nullable <c>long</c>, <c>int</c>, or <c>short</c>.
    /// </summary>
    public static Func<object, long> EmitUnboxedNumericVersionGetter(
        Type domainType,
        MemberInfo member,
        Type memberType)
    {
        if (!IsNonNullableNumericVersionType(memberType))
        {
            throw new NotSupportedException(
                $"Unboxed numeric version getter on '{domainType.Name}.{member.Name}' requires non-nullable long, int, or short (found '{memberType.FullName}').");
        }

        var dm = new DynamicMethod(
            $"SagaVerUnboxed_{domainType.Name}_{member.Name}_{Guid.NewGuid():N}",
            typeof(long),
            [typeof(object)],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        EmitMemberLoad(il, domainType, member);

        if (memberType != typeof(long))
            il.Emit(OpCodes.Conv_I8);

        il.Emit(OpCodes.Ret);
        return (Func<object, long>)dm.CreateDelegate(typeof(Func<object, long>));
    }

    private static Func<object, object?> EmitBoxedMemberGetter(Type domainType, MemberInfo member, Type memberType)
    {
        var dm = new DynamicMethod(
            $"SagaGet_{domainType.Name}_{member.Name}_{Guid.NewGuid():N}",
            typeof(object),
            [typeof(object)],
            domainType.Module,
            skipVisibility: true);

        ILGenerator il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, domainType);
        EmitMemberLoad(il, domainType, member);
        EmitBoxValueForPool(il, memberType);
        il.Emit(OpCodes.Ret);

        return (Func<object, object?>)dm.CreateDelegate(typeof(Func<object, object?>));
    }

    private static void EmitMemberLoad(ILGenerator il, Type domainType, MemberInfo member)
    {
        if (member is PropertyInfo prop)
        {
            MethodInfo getter = prop.GetGetMethod(nonPublic: true)
                ?? throw new InvalidOperationException($"Property '{domainType.Name}.{prop.Name}' has no accessible getter.");
            il.Emit(getter.IsVirtual ? OpCodes.Callvirt : OpCodes.Call, getter);
        }
        else if (member is FieldInfo field)
        {
            il.Emit(OpCodes.Ldfld, field);
        }
        else
        {
            throw new NotSupportedException($"Unsupported member type '{member.MemberType}' on '{domainType.Name}.{member.Name}'.");
        }
    }

    private static void EmitBoxValueForPool(ILGenerator il, Type memberType)
    {
        if (memberType.IsEnum)
        {
            il.Emit(OpCodes.Box, Enum.GetUnderlyingType(memberType));
        }
        else if (Nullable.GetUnderlyingType(memberType) is { IsEnum: true } nullableEnum)
        {
            LocalBuilder nullEnumLocal = il.DeclareLocal(memberType);
            Label isNullLabel = il.DefineLabel();
            Label doneLabel = il.DefineLabel();

            il.Emit(OpCodes.Stloc, nullEnumLocal);
            il.Emit(OpCodes.Ldloca, nullEnumLocal);
            il.Emit(OpCodes.Call, memberType.GetProperty("HasValue")!.GetGetMethod()!);
            il.Emit(OpCodes.Brfalse_S, isNullLabel);

            il.Emit(OpCodes.Ldloca, nullEnumLocal);
            il.Emit(OpCodes.Call, memberType.GetProperty("Value")!.GetGetMethod()!);
            il.Emit(OpCodes.Box, Enum.GetUnderlyingType(nullableEnum));
            il.Emit(OpCodes.Br_S, doneLabel);

            il.MarkLabel(isNullLabel);
            il.Emit(OpCodes.Ldnull);

            il.MarkLabel(doneLabel);
        }
        else if (memberType.IsValueType)
        {
            il.Emit(OpCodes.Box, memberType);
        }
    }

    private static object? ApplyMaskRaw(object? rawValue, int maskModeValue) =>
        SagaMaskingHelper.ApplyMask(rawValue, (ESagaMaskMode)maskModeValue);

    private static void RecordDelta(
        List<SagaFieldDelta> deltas,
        string columnName,
        object? oldValue,
        object? newValue,
        int maskModeValue)
    {
        var maskMode = (ESagaMaskMode)maskModeValue;
        deltas.Add(new SagaFieldDelta(
            columnName,
            SagaMaskingHelper.ApplyMask(oldValue, maskMode),
            SagaMaskingHelper.ApplyMask(newValue, maskMode),
            maskMode));
    }

    private static bool ByteArraySequenceEqual(byte[]? left, byte[]? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.AsSpan().SequenceEqual(right.AsSpan());
    }

    private static bool ReadOnlyMemoryByteSequenceEqual(ReadOnlyMemory<byte> left, ReadOnlyMemory<byte> right) =>
        left.Span.SequenceEqual(right.Span);

    private static bool ArraySequenceEqualGeneric<T>(T[]? left, T[]? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        return left.SequenceEqual(right);
    }
}
