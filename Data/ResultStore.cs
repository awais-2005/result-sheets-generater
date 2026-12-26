using Microsoft.EntityFrameworkCore;
using ResultSheetGenerator.Entities;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Data;

/// <summary>Thrown for problems the teacher can fix (a mark above its maximum, a name that is too long...).</summary>
public class ValidationFailure : Exception
{
    public ValidationFailure(string message) : base(message) { }
}

/// <summary>Result sheets, students, marks and assistant chat of one teacher.</summary>
public class ResultStore
{
    private readonly AppDbContext _db;
    public ResultStore(AppDbContext db) => _db = db;

    public async Task<List<ResultSummary>> ListAsync(string userId)
    {
        var rows = await _db.ResultSessions.AsNoTracking()
            .Where(r => r.OwnerId == userId)
            .OrderByDescending(r => r.UpdatedUtc)
            .Select(r => new { r.Id, r.Title, Subject = r.Template!.Subject, Students = r.Students.Count })
            .ToListAsync();
        return rows.Select(r => new ResultSummary(r.Id.ToString(), r.Title, r.Subject, r.Students)).ToList();
    }

    public Task<bool> ExistsAsync(string userId, Guid id) =>
        _db.ResultSessions.AnyAsync(r => r.Id == id && r.OwnerId == userId);

    public async Task<ResultSession?> GetAsync(string userId, Guid id)
    {
        var e = await _db.ResultSessions.AsNoTracking()
            .Include(r => r.Template).ThenInclude(t => t!.Clos).ThenInclude(c => c.Items)
            .Include(r => r.Template).ThenInclude(t => t!.Grades)
            .Include(r => r.Students).ThenInclude(s => s.Marks)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId);
        if (e == null) return null;

        var model = Mapping.ToModel(e);
        if (e.Template?.LabTemplateId is Guid labId)
        {
            var lab = await _db.Templates.AsNoTracking()
                .Include(t => t.Clos).ThenInclude(c => c.Items)
                .Include(t => t.Grades)
                .AsSplitQuery()
                .FirstOrDefaultAsync(t => t.Id == labId && t.OwnerId == userId && t.IsSnapshot);
            if (lab != null) model.Template.Lab = Mapping.ToModel(lab);
        }
        return model;
    }

    /// <summary>Saves the students and their marks (and a new title). Null = sheet not found.</summary>
    public async Task<SaveResultResponse?> SaveAsync(string userId, Guid id, ResultSession incoming)
    {
        var session = await _db.ResultSessions
            .Include(r => r.Students).ThenInclude(s => s.Marks)
            .FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId);
        if (session == null) return null;

        var labId = await _db.Templates.Where(t => t.Id == session.TemplateId).Select(t => t.LabTemplateId).FirstOrDefaultAsync();
        var maxById = await _db.Items
            .Where(i => i.Clo!.TemplateId == session.TemplateId || (labId != null && i.Clo!.TemplateId == labId))
            .ToDictionaryAsync(i => i.Id, i => new { i.Max, i.Name });

        var students = incoming.Students ?? new List<Student>();
        Validate(students, maxById.ToDictionary(k => k.Key, v => (v.Value.Max, v.Value.Name)));

        if (!string.IsNullOrWhiteSpace(incoming.Title)) session.Title = Mapping.Cut(incoming.Title, 200);

        var existing = session.Students.ToDictionary(s => s.Id);
        var kept = new HashSet<Guid>();
        var ordered = new List<(StudentEntity Entity, Student Source)>();

        for (var pos = 0; pos < students.Count; pos++)
        {
            var src = students[pos];
            StudentEntity entity;
            if (Guid.TryParse(src.Id, out var sid) && existing.TryGetValue(sid, out var found))
            {
                entity = found;
            }
            else
            {
                entity = new StudentEntity { Id = Guid.NewGuid(), ResultSessionId = session.Id };
                session.Students.Add(entity);
            }
            kept.Add(entity.Id);
            entity.Position = pos;
            entity.Roll = (src.Roll ?? "").Trim();
            entity.Name = (src.Name ?? "").Trim();

            var wanted = (src.Marks ?? new())
                .Where(kv => kv.Value.HasValue && Guid.TryParse(kv.Key, out var k) && maxById.ContainsKey(k))
                .ToDictionary(kv => Guid.Parse(kv.Key), kv => kv.Value!.Value);

            foreach (var mark in entity.Marks.Where(m => !wanted.ContainsKey(m.ItemId)).ToList())
            {
                entity.Marks.Remove(mark);
                _db.StudentMarks.Remove(mark);
            }
            foreach (var (itemId, value) in wanted)
            {
                var current = entity.Marks.FirstOrDefault(m => m.ItemId == itemId);
                if (current == null) entity.Marks.Add(new StudentMarkEntity { StudentId = entity.Id, ItemId = itemId, Value = value });
                else current.Value = value;
            }
            ordered.Add((entity, src));
        }

        foreach (var gone in session.Students.Where(s => !kept.Contains(s.Id)).ToList())
        {
            session.Students.Remove(gone);
            _db.Students.Remove(gone);
        }

        session.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return new SaveResultResponse
        {
            Title = session.Title,
            Students = ordered.Select(o => new SavedStudent(o.Entity.Id.ToString(), o.Source.Cid ?? "")).ToList()
        };
    }

    /// <summary>Saves the colour rules of a sheet. False = sheet not found.</summary>
    public async Task<bool> SetHighlightsAsync(string userId, Guid id, List<HighlightRule> rules)
    {
        var problem = HighlightRule.Problem(rules);
        if (problem != null) throw new ValidationFailure(problem);
        var session = await _db.ResultSessions.FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId);
        if (session == null) return false;
        session.HighlightsJson = System.Text.Json.JsonSerializer.Serialize(rules);
        session.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return true;
    }

    private static void Validate(List<Student> students, Dictionary<Guid, (double Max, string Name)> items)
    {
        if (students.Count > 2000) throw new ValidationFailure("A result sheet can hold at most 2000 students.");

        var problems = new List<string>();
        for (var i = 0; i < students.Count; i++)
        {
            var s = students[i];
            var label = string.IsNullOrWhiteSpace(s.Name) ? $"Student {i + 1}" : s.Name.Trim();
            if ((s.Roll ?? "").Trim().Length > 50) throw new ValidationFailure($"{label}: the roll number can be at most 50 characters.");
            if ((s.Name ?? "").Trim().Length > 200) throw new ValidationFailure($"Student {i + 1}: the name can be at most 200 characters.");

            foreach (var (key, value) in s.Marks ?? new())
            {
                if (!value.HasValue || !Guid.TryParse(key, out var itemId) || !items.TryGetValue(itemId, out var item)) continue;
                var v = value.Value;
                if (double.IsNaN(v) || double.IsInfinity(v) || v < 0)
                    problems.Add($"{label}: {item.Name} has an invalid mark ({v}).");
                else if (v > item.Max)
                    problems.Add($"{label}: {item.Name} is {v}, above the maximum of {item.Max}.");
            }
        }
        if (problems.Count > 0)
        {
            var shown = string.Join(" ", problems.Take(4));
            var more = problems.Count > 4 ? $" And {problems.Count - 4} more." : "";
            throw new ValidationFailure("Some marks are not valid. " + shown + more);
        }
    }

    public async Task<bool> DeleteAsync(string userId, Guid id)
    {
        var row = await _db.ResultSessions.Where(r => r.Id == id && r.OwnerId == userId)
            .Select(r => new { r.Id, r.TemplateId }).FirstOrDefaultAsync();
        if (row == null) return false;

        var labId = await _db.Templates.Where(t => t.Id == row.TemplateId).Select(t => t.LabTemplateId).FirstOrDefaultAsync();

        await using var tx = await _db.Database.BeginTransactionAsync();
        await _db.StudentMarks.Where(m => m.Student!.ResultSessionId == id).ExecuteDeleteAsync();
        await _db.ChatMessages.Where(m => m.ResultSessionId == id).ExecuteDeleteAsync();
        await _db.Students.Where(s => s.ResultSessionId == id).ExecuteDeleteAsync();
        await _db.ResultSessions.Where(r => r.Id == id).ExecuteDeleteAsync();
        await _db.Templates.Where(t => (t.Id == row.TemplateId || (labId != null && t.Id == labId)) && t.IsSnapshot).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return true;
    }

    // ------------------------------------------------------------ assistant chat

    public async Task<List<AiHistoryMessage>> GetMessagesAsync(Guid resultId, int take = 40)
    {
        var rows = await _db.ChatMessages.AsNoTracking()
            .Where(m => m.ResultSessionId == resultId)
            .OrderByDescending(m => m.CreatedUtc)
            .Take(take)
            .ToListAsync();
        rows.Reverse();
        return rows.Select(m => new AiHistoryMessage
        {
            Id = m.Id.ToString(), Role = m.Role, Text = m.Text, ChangeSummary = m.ChangeSummary, ChangeStatus = m.ChangeStatus
        }).ToList();
    }

    public async Task<Guid> AddMessageAsync(Guid resultId, string role, string text, string? summary = null, string? status = null)
    {
        var m = new ChatMessageEntity
        {
            Id = Guid.NewGuid(), ResultSessionId = resultId, Role = role,
            Text = Mapping.Cut(text, 20000), ChangeSummary = summary, ChangeStatus = status
        };
        _db.ChatMessages.Add(m);
        await _db.SaveChangesAsync();
        return m.Id;
    }

    public async Task<bool> SetOutcomeAsync(string userId, Guid messageId, string status, string? summary)
    {
        var m = await _db.ChatMessages.FirstOrDefaultAsync(x => x.Id == messageId && x.ResultSession!.OwnerId == userId);
        if (m == null) return false;
        m.ChangeStatus = Mapping.Cut(status, 20);
        if (summary != null) m.ChangeSummary = Mapping.Cut(summary, 2000);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task ClearMessagesAsync(Guid resultId) =>
        await _db.ChatMessages.Where(m => m.ResultSessionId == resultId).ExecuteDeleteAsync();
}
