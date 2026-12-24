using Microsoft.EntityFrameworkCore;
using MiniNotify.Models;

namespace MiniNotify.Data;

public class AppDbContext : DbContext
{
    private readonly Guid _orgId;
    internal bool Seeding;
    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant) : base(options) => _orgId = tenant.OrgId;

    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<TemplateVersion> TemplateVersions => Set<TemplateVersion>();
    public DbSet<RoutingRule> RoutingRules => Set<RoutingRule>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AudienceSegment> AudienceSegments => Set<AudienceSegment>();
    public DbSet<AudienceContact> AudienceContacts => Set<AudienceContact>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<AbTemplateTest> AbTemplateTests => Set<AbTemplateTest>();
    public DbSet<ProviderHealth> ProviderHealths => Set<ProviderHealth>();
    public DbSet<WebhookEventLog> WebhookEventLogs => Set<WebhookEventLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        if (Database.IsNpgsql()) b.HasDefaultSchema("mininotify");
        b.Entity<Org>().HasIndex(x => x.ApiKey).IsUnique();
        b.Entity<Template>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<TemplateVersion>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.TemplateId, x.Version });
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<RoutingRule>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<Notification>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Status });
            e.HasIndex(x => new { x.OrgId, x.IsDeadLetter });
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<AudienceSegment>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<AudienceContact>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.SegmentId });
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<Campaign>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
            e.Property(x => x.EstimatedCostVnd).HasPrecision(18, 2);
            e.Property(x => x.ActualCostVnd).HasPrecision(18, 2);
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<AbTemplateTest>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.Code }).IsUnique();
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<ProviderHealth>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.ProviderCode }).IsUnique();
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
        b.Entity<WebhookEventLog>(e =>
        {
            e.HasIndex(x => new { x.OrgId, x.CreatedAt });
            e.HasQueryFilter(x => x.OrgId == _orgId);
        });
    }

    public override int SaveChanges() { StampOrg(); return base.SaveChanges(); }
    public override Task<int> SaveChangesAsync(CancellationToken ct = default) { StampOrg(); return base.SaveChangesAsync(ct); }
    private void StampOrg()
    {
        if (Seeding) return; // dữ liệu mẫu tạo cho nhiều tổ chức cùng lúc
        foreach (var e in ChangeTracker.Entries<IOrgOwned>())
            if (e.State == EntityState.Added) e.Entity.OrgId = _orgId; // không nhận mã tổ chức từ thân yêu cầu
            else if (e.State == EntityState.Modified && e.Property(x => x.OrgId).IsModified) e.Entity.OrgId = e.Property(x => x.OrgId).OriginalValue;
    }
}
