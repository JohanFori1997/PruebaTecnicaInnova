using PruebaTecnicaInnova.Common;
using PruebaTecnicaInnova.Models;
using PruebaTecnicaInnova.Repositories;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace PruebaTecnicaInnova.Test.Infrastructure;

// Repositorio que falla en todas las operaciones con la excepción indicada.
// Con failAfterAwait la Task falla después de un await, como un acceso a datos
// real; sin él, la excepción se lanza de forma síncrona.
public sealed class ThrowingProductRepository(
    Exception exception,
    bool failAfterAwait = false) : IProductRepository
{
    private readonly ConcurrentQueue<string> _operations = new();

    // Operaciones invocadas, para comprobar qué ruta se ejercitó
    public IReadOnlyCollection<string> Operations => _operations;

    public Task<IEnumerable<Product>> GetAllProductsAsync() =>
        Fail<IEnumerable<Product>>();

    public Task<Product?> GetProductByIdAsync(int id) => Fail<Product?>();

    public Task<Product> AddProductAsync(Product product) => Fail<Product>();

    public Task<Product?> UpdateProductAsync(Product product) => Fail<Product?>();

    public Task<bool> DeleteProductAsync(int id) => Fail<bool>();

    public Task<IEnumerable<Product>> GetProductsByMinPriceAsync(decimal minPrice) =>
        Fail<IEnumerable<Product>>();

    public Task<PagedResult<Product>> GetPagedProductsAsync(int pageNumber, int pageSize) =>
        Fail<PagedResult<Product>>();

    private Task<T> Fail<T>([CallerMemberName] string operation = "")
    {
        _operations.Enqueue(operation);

        return failAfterAwait ? FailAfterAwaitAsync<T>() : throw exception;
    }

    private async Task<T> FailAfterAwaitAsync<T>()
    {
        await Task.Yield();

        throw exception;
    }
}
