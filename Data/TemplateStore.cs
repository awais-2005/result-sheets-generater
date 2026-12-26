using Microsoft.EntityFrameworkCore;
using ResultSheetGenerator.Entities;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Data;

/// <summary>Templates of one teacher. Every method takes the user id, so a teacher can never reach another teacher's data.</summary>
public class TemplateStore
{
    private readonly AppDbContext _db;
    public TemplateStore(AppDbContext db) => _db = db;

    private IQueryable<TemplateEntity> Full(bool track = false)
    {
        IQueryable<TemplateEntity> q = _db.Templates;
        if (!track) q = q.AsNoTracking();
        return q.Include(t => t.Clos).ThenInclude(c => c.Items).Include(t => t.Grades).AsSplitQuery();
    }

    public async Task<List<TemplateSummary>> ListAsync(string userId)
    {
        var rows = await _db.Templates.AsNoTracking()
            .Where(t => t.OwnerId == userId && !t.IsSnapshot)
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.Subject, t.IsLab, HasLab = t.LabTemplateId != null })
            .ToListAsync();
        return rows.Select(r => new TemplateSummary(r.Id.ToString(), r.Name, r.Subject, r.IsLab, r.HasLab)).ToList();
    }

    public async Task<Template?> GetAsync(string userId, Guid id)
    {
        var e = await Full().FirstOrDefaultAsync(t => t.Id == id && t.OwnerId == userId && !t.IsSnapshot);
        if (e == null) return null;

        var model = Mapping.ToModel(e);
        if (e.LabTemplateId is Guid labId)
        {
            var lab = await Full().FirstOrDefaultAsync(t => t.Id == labId && t.OwnerId == userId && !t.IsSnapshot && t.IsLab);
            if (lab != null) model.Lab = Mapping.ToModel(lab);
            else model.LabTemplateId = null;
        }
        return model;
    }

    /// <summary>Creates the template, or updates it when the model carries the id of one of the user's templates. Null = not found.</summary>
    public async Task<Template?> SaveAsync(string userId, Template model)
    {
        // A theory template with a lab: create or update the lab template first, then link it. All or nothing.
        await using var tx = await _db.Database.BeginTransactionAsync();
        model.LabTemplateId = null;
        if (!model.IsLab && model.Lab != null)
        {
            model.Lab.IsLab = true;
            model.Lab.Lab = null;
            var lab = await SaveOneAsync(userId, model.Lab);
            if (lab == null) return null;
            model.LabTemplateId = lab.Id;
        }
        var saved = await SaveOneAsync(userId, model);
        if (saved != null) await tx.CommitAsync();
        return saved;
    }

    private async Task<Template?> SaveOneAsync(string userId, Template model)
    {
        if (Guid.TryParse(model.Id, out var id))
        {
            // A theory template can never turn into a lab template (or back).
            var e = await Full(track: true).FirstOrDefaultAsync(t => t.Id == id && t.OwnerId == userId && !t.IsSnapshot && t.IsLab == model.IsLab);
            if (e == null) return null;

            Mapping.Apply(model, e);
            _db.Clos.RemoveRange(e.Clos);
            _db.GradeBands.RemoveRange(e.Grades);
            e.Clos = Mapping.BuildClos(model);
            e.Grades = Mapping.BuildGrades(model);
            await _db.SaveChangesAsync();
            return Mapping.ToModel(e);
        }

        var created = Mapping.FromModel(model, userId, snapshot: false);
        _db.Templates.Add(created);
        await _db.SaveChangesAsync();
        return Mapping.ToModel(created);
    }

    public async Task<Template?> DuplicateAsync(string userId, Guid id)
    {
        var source = await GetAsync(userId, id);
        if (source == null) return null;
        source.Name = Mapping.Cut(source.Name, 192) + " (copy)";
        var copy = Mapping.FromModel(source, userId, snapshot: false);
        _db.Templates.Add(copy);
        await _db.SaveChangesAsync();
        return Mapping.ToModel(copy);
    }

    public async Task<bool> DeleteAsync(string userId, Guid id)
    {
        // Result sheets keep their own copy of the template, so they are not affected.
        var n = await _db.Templates.Where(t => t.Id == id && t.OwnerId == userId && !t.IsSnapshot).ExecuteDeleteAsync();
        // Courses that linked a deleted lab template no longer have a lab.
        if (n > 0)
            await _db.Templates.Where(t => t.OwnerId == userId && !t.IsSnapshot && t.LabTemplateId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LabTemplateId, (Guid?)null));
        return n > 0;
    }

    /// <summary>Starts a result sheet from a template. The sheet gets its own copy of the template.</summary>
    public async Task<Guid?> StartResultAsync(string userId, Guid templateId, string? title)
    {
        var template = await GetAsync(userId, templateId);
        if (template == null) return null;

        var snapshot = Mapping.FromModel(template, userId, snapshot: true);
        snapshot.LabTemplateId = null;
        if (template.Lab != null)
        {
            var labSnapshot = Mapping.FromModel(template.Lab, userId, snapshot: true);
            _db.Templates.Add(labSnapshot);
            snapshot.LabTemplateId = labSnapshot.Id;
        }
        var result = new ResultSessionEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = userId,
            Title = Mapping.Cut(string.IsNullOrWhiteSpace(title) ? template.Name : title, 200),
            SourceTemplateId = templateId,
            Template = snapshot
        };
        _db.ResultSessions.Add(result);
        await _db.SaveChangesAsync();
        return result.Id;
    }
}
