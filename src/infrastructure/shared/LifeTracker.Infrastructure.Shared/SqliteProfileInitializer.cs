namespace LifeTracker.Infrastructure.Shared;

/// <summary>Initializes the sole local owner without changing an existing profile.</summary>
public static class SqliteProfileInitializer
{
    public static async Task<Guid> InitializeAsync(SqliteStore store, CancellationToken ct) => await store.WithConnectionAsync(async () =>
    {
        await using var command = store.Connection.CreateCommand();
        command.CommandText = "SELECT id FROM profiles WHERE active=1;";
        if (await command.ExecuteScalarAsync(ct) is string existing)
        {
            return Guid.Parse(existing);
        }

        command.CommandText = "SELECT COUNT(*) FROM profiles;";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(ct)) != 0)
        {
            throw new InvalidDataException("Owner profile recovery is required.");
        }

        var profile = Guid.NewGuid();
        command.CommandText = "INSERT INTO profiles(id) VALUES ($id);";
        command.Parameters.AddWithValue("$id", profile.ToString("D"));
        await command.ExecuteNonQueryAsync(ct);
        return profile;
    }, ct);
}
