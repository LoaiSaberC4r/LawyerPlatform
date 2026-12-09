using System.Linq.Expressions;
using System.Text;
using LawyerPlatform.Domain.Lawyers;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.BusinessExports;

// Keep parity with the admin list's LawyerProfileCompletionCalculator inputs.
// Binary comparisons avoid SQL Server collation, padding and accent equivalences.
internal static class ExportCompleteness
{
    private const string SqlBinary = "Latin1_General_100_BIN2";
    private static readonly string Whitespace = new(Enumerable.Range(0, char.MaxValue + 1)
        .Select(value => (char)value).Where(char.IsWhiteSpace).ToArray());
    private static readonly Lazy<Dictionary<string, HashSet<string>>> OrdinalCaseGroups = new(BuildCaseGroups);

    public static Expression<Func<LawyerProfile, bool>> Predicate(IReadOnlyList<string> required, bool sqlServer)
    {
        if (required.Count == 0)
        {
            return _ => false;
        }

        var present = HasNonWhitespace(sqlServer);

        Expression<Func<LawyerProfile, bool>> criteria = profile =>
            profile.YearsOfExperience >= 0 &&
            profile.Specializations.Any(specialization => specialization.LegalSpecialization.IsActive);
        var parameter = criteria.Parameters[0];
        var body = criteria.Body;
        foreach (var property in new[] { nameof(LawyerProfile.FullName), nameof(LawyerProfile.ProfessionalTitle),
                     nameof(LawyerProfile.ProfessionalRegistrationNumber) })
        {
            body = Expression.AndAlso(body, Expression.Invoke(present, Expression.Property(parameter, property)));
        }

        Expression<Func<LawyerProfile, bool>> hasOffice = profile =>
            profile.Offices.Any(office => office.IsPrimary && office.IsActive && office.Area.IsActive &&
                office.City.IsActive && office.Governorate.IsActive && office.Area.CityId == office.CityId &&
                office.City.GovernorateId == office.GovernorateId);
        // Bind address inside the same correlated office row as the hierarchy.
        var officeAny = (MethodCallExpression)hasOffice.Body;
        var officePredicate = (LambdaExpression)officeAny.Arguments[1];
        var address = Expression.Property(officePredicate.Parameters[0], nameof(LawyerOffice.DetailedAddress));
        var completeOffice = officeAny.Update(null,
            [officeAny.Arguments[0], Expression.Lambda(Expression.AndAlso(officePredicate.Body,
                Expression.Invoke(present, address)), officePredicate.Parameters)]);
        body = Expression.AndAlso(body, Expression.Invoke(
            Expression.Lambda<Func<LawyerProfile, bool>>(completeOffice, hasOffice.Parameters[0]), parameter));

        foreach (var documentType in required.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var matchesType = MatchDocumentType(documentType, sqlServer);
            Expression<Func<LawyerProfile, bool>> activeDocument = profile => profile.Documents.Any(document => !document.IsDeleted);
            var documentAny = (MethodCallExpression)activeDocument.Body;
            var documentFilter = (LambdaExpression)documentAny.Arguments[1];
            var exactType = Expression.Invoke(matchesType,
                Expression.Property(documentFilter.Parameters[0], nameof(LawyerDocument.DocumentType)));
            var documentMatch = documentAny.Update(null,
                [documentAny.Arguments[0], Expression.Lambda(Expression.AndAlso(documentFilter.Body, exactType), documentFilter.Parameters)]);
            body = Expression.AndAlso(body, Expression.Invoke(
                Expression.Lambda<Func<LawyerProfile, bool>>(documentMatch, activeDocument.Parameters[0]), parameter));
        }

        return Expression.Lambda<Func<LawyerProfile, bool>>(body, parameter);
    }

    private static Expression<Func<string?, bool>> HasNonWhitespace(bool sqlServer)
    {
        if (sqlServer)
        {
            var pattern = $"%[^{Whitespace}]%";
            return text => text != null && EF.Functions.Like(EF.Functions.Collate(text, SqlBinary), pattern);
        }

        // The integration host's SQLite provider has no SQL Server bracket pattern support.
        var parameter = Expression.Parameter(typeof(string), "text");
        Expression stripped = parameter;
        var replace = typeof(string).GetMethod(nameof(string.Replace), [typeof(string), typeof(string)])!;
        foreach (var space in Whitespace)
        {
            stripped = Expression.Call(stripped, replace, Expression.Constant(space.ToString()), Expression.Constant(string.Empty));
        }

        return Expression.Lambda<Func<string?, bool>>(Expression.AndAlso(
            Expression.NotEqual(parameter, Expression.Constant(null, typeof(string))),
            Expression.NotEqual(stripped, Expression.Constant(string.Empty))), parameter);
    }

    private static Expression<Func<string, bool>> MatchDocumentType(string required, bool sqlServer)
    {
        var length = sqlServer ? required.Length * sizeof(char) : required.EnumerateRunes().Count();
        Expression<Func<string, bool>> exactLength = sqlServer
            ? text => EF.Functions.DataLength(text) == length
            : text => text.Length == length;
        var parameter = exactLength.Parameters[0];
        var body = exactLength.Body;
        var offset = 0;
        foreach (var rune in required.EnumerateRunes())
        {
            var text = rune.ToString();
            var variants = OrdinalCaseGroups.Value.TryGetValue(text, out var alternatives) ? alternatives : [text];
            var width = sqlServer ? rune.Utf16SequenceLength : 1;
            var start = offset;
            offset += width;

            Expression equivalent = Expression.Constant(false);
            foreach (var variant in variants)
            {
                var candidate = variant;
                Expression<Func<string, bool>> sameRune = sqlServer
                    ? value => EF.Functions.Collate(value, SqlBinary).Substring(start, width) == candidate
                    : value => EF.Functions.Collate(value, "BINARY").Substring(start, width) == candidate;
                equivalent = Expression.OrElse(equivalent, Expression.Invoke(sameRune, parameter));
            }

            body = Expression.AndAlso(body, equivalent);
        }

        return Expression.Lambda<Func<string, bool>>(body, parameter);
    }

    private static Dictionary<string, HashSet<string>> BuildCaseGroups()
    {
        var groups = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        for (var value = 0; value <= 0x10FFFF; value++)
        {
            if (!Rune.TryCreate(value, out var rune))
            {
                continue;
            }

            var upper = Rune.ToUpperInvariant(rune);
            var lower = Rune.ToLowerInvariant(rune);
            if (rune == upper && rune == lower)
            {
                continue;
            }

            foreach (var equivalent in new[] { rune, upper, lower })
            {
                var text = equivalent.ToString();
                if (!groups.TryGetValue(text, out var group))
                {
                    group = new HashSet<string>(StringComparer.Ordinal);
                    groups.Add(text, group);
                }

                group.Add(text);
            }
        }

        return groups;
    }
}
