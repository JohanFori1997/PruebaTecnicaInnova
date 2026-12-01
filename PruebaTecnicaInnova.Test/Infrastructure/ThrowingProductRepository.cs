using PruebaTecnicaInnova.Common;
using PruebaTecnicaInnova.Models;
using PruebaTecnicaInnova.Repositories;

namespace PruebaTecnicaInnova.Test.Infrastructure;

// Repositorio que falla en todas las operaciones con la excepción indicada
public sealed class ThrowingProductRepository(Exception exception) : IProductRepository
{
    public Task<IEnumerable<Product>> GetAllProductsAsync() => throw exception;

    public Task<Product?> GetProductByIdAsync(int id) => throw exception;

    public Task<Product> AddProductAsync(Product product) => throw exception;

    public Task<Product?> UpdateProductAsync(Product product) => throw exception;

    public Task<bool> DeleteProductAsync(int id) => throw exception;

    public Task<IEnumerable<Product>> GetProductsByMinPriceAsync(decimal minPrice) =>
        throw exception;

    public Task<PagedResult<Product>> GetPagedProductsAsync(int pageNumber, int pageSize) =>
        throw exception;
}
