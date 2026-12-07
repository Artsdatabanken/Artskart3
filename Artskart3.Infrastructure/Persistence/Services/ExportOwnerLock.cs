using Artskart3.Core.Application.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Artskart3.Infrastructure.Persistence.Services;

internal static class ExportOwnerLock
{
    internal static async Task<bool> TryAcquireAsync(IArtsKartDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("Låsing av eksporteier krever en transaksjon.");
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 5000;
            SELECT @result;
            """;

        var resource = command.CreateParameter();
        resource.ParameterName = "@resource";
        resource.Value = $"CsvExport:{userId:N}";
        command.Parameters.Add(resource);

        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) >= 0;
    }
}
