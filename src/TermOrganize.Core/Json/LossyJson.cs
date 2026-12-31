// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using System.Text.Json.Serialization;

namespace TermOrganize.Core;

/// <summary>Tracks skipped rows and settings that could only be read as defaults.</summary>
internal sealed class SkippedEntries
{
    public int Count { get; set; }
    public bool SettingsUnreadable { get; set; }
}

public sealed class DegreePlanConverter : JsonConverter<DegreePlan>
{
    public override DegreePlan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        return ReadObject(doc.RootElement, options, new SkippedEntries());
    }

    internal static DegreePlan ReadObject(JsonElement root, JsonSerializerOptions options, SkippedEntries skipped)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Degree plan must be an object.");
        var inner = Without<DegreePlanConverter>(options);
        var plan = new DegreePlan
        {
            Id = GuidOrNew(root, "id"),
            Revision = IntOr(root, "revision"),
            Name = StringOr(root, "name", "Degree Plan"),
            Program = StringOrNull(root, "program"),
            StudentName = StringOrNull(root, "studentName"),
            StudentID = StringOrNull(root, "studentID"),
            IsPrimary = BoolOr(root, "isPrimary", false),
            ImportedFrom = StringOrNull(root, "importedFrom"),
            CatalogYear = IntOrNull(root, "catalogYear"),
            CatalogProgramPath = StringOrNull(root, "catalogProgramPath"),
            CatalogProgramTitle = StringOrNull(root, "catalogProgramTitle"),
            ConcentrationID = StringOrNull(root, "concentrationID"),
        };
        if (root.TryGetProperty("completed", out var completed))
            plan.Completed = completed.Deserialize<List<DegreePlanCourse>>(inner) ?? [];
        if (root.TryGetProperty("terms", out var terms))
            plan.Terms = terms.Deserialize<List<DegreePlanTerm>>(inner) ?? [];
        if (plan.Completed.Any(row => row is null) || plan.Terms.Any(term =>
            term is null || term.Courses is null || term.Courses.Any(row => row is null)))
            throw new JsonException("Invalid degree plan row.");
        plan.PrintedAt = DateOrNull(root, "printedAt", inner);
        plan.CreatedAt = DateOr(root, "createdAt", inner, DateTimeOffset.UtcNow);
        plan.UpdatedAt = DateOr(root, "updatedAt", inner, plan.CreatedAt);
        plan.Substitutions = Rows<RequirementSubstitution>(root, "substitutions", inner, skipped, Usable);
        plan.Equivalences = Rows<CourseEquivalence>(root, "courseEquivalences", inner, skipped, Usable);
        return plan;
    }

    public override void Write(Utf8JsonWriter writer, DegreePlan value, JsonSerializerOptions options)
    {
        var inner = Without<DegreePlanConverter>(options);
        JsonSerializer.Serialize(writer, value, inner);
    }

    internal static JsonSerializerOptions Without<TConverter>(JsonSerializerOptions options) where TConverter : JsonConverter
    {
        var copy = new JsonSerializerOptions(options);
        for (var i = copy.Converters.Count - 1; i >= 0; i--)
            if (copy.Converters[i] is TConverter) copy.Converters.RemoveAt(i);
        return copy;
    }

    private static Guid GuidOrNew(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out var id))
            return id;
        return Guid.NewGuid();
    }

    private static string StringOr(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() ?? fallback : fallback;

    private static string? StringOrNull(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static bool BoolOr(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : fallback;

    private static int IntOr(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n) ? n : 0;

    private static int? IntOrNull(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n) ? n : null;

    private static DateTimeOffset? DateOrNull(JsonElement root, string name, JsonSerializerOptions options)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind is JsonValueKind.Null) return null;
        try { return el.Deserialize<DateTimeOffset>(options); }
        catch (JsonException) { return null; }
    }

    private static DateTimeOffset DateOr(JsonElement root, string name, JsonSerializerOptions options, DateTimeOffset fallback) =>
        DateOrNull(root, name, options) ?? fallback;

    /// <summary>Reads each row by itself, so a damaged row does not hide the ones beside it.</summary>
    private static List<T> Rows<T>(JsonElement root, string name, JsonSerializerOptions options, SkippedEntries skipped, Func<T, bool> usable)
        where T : class
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return [];
        if (el.ValueKind != JsonValueKind.Array)
        {
            skipped.Count++;
            return [];
        }
        var rows = new List<T>();
        foreach (var item in el.EnumerateArray())
        {
            T? row = null;
            try { row = item.Deserialize<T>(options); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
            if (row is not null && usable(row)) rows.Add(row);
            else skipped.Count++;
        }
        return rows;
    }

    // An explicit null replaces a property's default, and the audit expects every one of these.
    private static bool Usable(RequirementSubstitution row)
    {
        row.RuleID ??= "";
        row.RuleTitle ??= "";
        row.Note ??= "";
        return row.Change switch
        {
            null => false,
            SubstitutionChange.CountCourseChange count => Usable(count.Course),
            SubstitutionChange.ReplaceChange replace => replace.Replacement.Courses?.All(Usable) == true,
            _ => true,
        };
    }

    private static bool Usable(CourseEquivalence row)
    {
        row.Note ??= "";
        return Usable(row.Course) && Usable(row.CountsAs);
    }

    private static bool Usable(CourseKey key) => !string.IsNullOrEmpty(key.Subject) && !string.IsNullOrEmpty(key.Number);
}

public sealed class UserDataConverter : JsonConverter<UserData>
{
    public override UserData Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        try { return ReadObject(doc.RootElement, options, new SkippedEntries()); }
        catch (InvalidOperationException error) { throw new JsonException("Invalid text in user data.", error); }
    }

    internal static UserData ReadObject(JsonElement root, JsonSerializerOptions options, SkippedEntries skipped)
    {
        var inner = DegreePlanConverter.Without<UserDataConverter>(options);
        var data = new UserData();
        if (root.ValueKind != JsonValueKind.Object) return data;
        if (root.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var v)) data.Version = v;
        if (root.TryGetProperty("preferences", out var prefs))
        {
            try { data.Preferences = prefs.Deserialize<AppPreferences>(inner) ?? new AppPreferences(); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                data.Preferences = new AppPreferences();
                skipped.SettingsUnreadable = true;
            }
        }
        data.Saved = Each<SavedCourse>(root, "saved", skipped, item => item.Deserialize<SavedCourse>(inner));
        data.Recents = Each<RecentCourse>(root, "recents", skipped, item => item.Deserialize<RecentCourse>(inner));
        data.Plans = Each<SchedulePlan>(root, "plans", skipped, item => item.Deserialize<SchedulePlan>(inner));
        data.Watchlist = Each<WatchItem>(root, "watchlist", skipped, item => item.Deserialize<WatchItem>(inner));
        data.SearchHistory = Each<string>(root, "searchHistory", skipped, item => item.Deserialize<string>(inner));
        data.DegreePlans = Each<DegreePlan>(root, "degreePlans", skipped, item => DegreePlanConverter.ReadObject(item, inner, skipped));
        data.LinkDegreeRows();
        return data;
    }

    public override void Write(Utf8JsonWriter writer, UserData value, JsonSerializerOptions options)
    {
        var inner = DegreePlanConverter.Without<UserDataConverter>(options);
        JsonSerializer.Serialize(writer, value, inner);
    }

    private static List<T> Each<T>(JsonElement root, string name, SkippedEntries skipped, Func<JsonElement, T?> read)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array) return [];
        var list = new List<T>();
        foreach (var item in el.EnumerateArray())
        {
            T? value = default;
            try { value = read(item); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
            if (value is not null) list.Add(value);
            else skipped.Count++;
        }
        return list;
    }
}
