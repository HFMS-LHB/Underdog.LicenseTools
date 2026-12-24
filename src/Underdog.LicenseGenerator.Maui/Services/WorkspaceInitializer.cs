using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Core.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 工作区一次性启动初始化协调器：
/// 确保平台密钥库就绪 → SQLite 建表/迁移 → 一次性平滑迁移旧版 keys.json 与独立 PEM 文件。
/// </summary>
public sealed class WorkspaceInitializer
{
    private readonly WorkspaceDatabase _database;
    private readonly ISecretProtector _protector;
    private readonly LegacyDataMigrator _migrator;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile bool _initialized;

    public WorkspaceInitializer(
        WorkspaceDatabase database,
        ISecretProtector protector,
        LegacyDataMigrator migrator)
    {
        _database = database;
        _protector = protector;
        _migrator = migrator;
    }

    public LegacyMigrationSummary? LastMigrationSummary { get; private set; }

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

#if ANDROID
            if (_protector is AndroidKeystoreSecretProtector androidProtector)
            {
                await androidProtector.EnsureKeyReadyAsync(cancellationToken).ConfigureAwait(false);
            }
#endif

            await _database.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            LastMigrationSummary = await _migrator.MigrateIfNeededAsync(cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
