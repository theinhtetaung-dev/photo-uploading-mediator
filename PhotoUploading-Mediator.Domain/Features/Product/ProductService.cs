using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Client;
using PhotoUploading_Mediator.DataAccess.AppDbContextModels;
using System;
using System.Collections.Generic;
using System.Text;

namespace PhotoUploading_Mediator.Domain.Features.Product;

public class ProductService : IProductService
{
    private readonly AppDbContext _dbContext;
    public ProductService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }


    public async Task<Result<ProductResModel>> CreateProductAsync(ProductCreateReqModel reqModel)
    {
        try
        {
            var product = new TblProduct
            {
                ProductName = reqModel.ProductName,
                Description = reqModel.Description,
                Price = reqModel.Price,
                StockQuantity = reqModel.StockQuantity,
                IsActive = reqModel.IsActive,
                CreatedAt = DateTime.UtcNow
            };
            await _dbContext.TblProducts.AddAsync(product);
            await _dbContext.SaveChangesAsync();
            var model = new ProductResModel
            {
                ProductName = product.ProductName,
                Description = product.Description,
                Price = product.Price,
                StockQuantity = product.StockQuantity
            };

            return Result<ProductResModel>.Success(model);
        }
        catch (Exception ex)
        {
            return Result<ProductResModel>.Failure(ex.Message);
        }

    }

    public async Task<Result<ProductResModel>> GetProductByIdAsync(int productId)
    {
        try
        {
            var model = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);

            if (model == null)
            {
                return Result<ProductResModel>.NotFound("Product not found");
            }

            var resModel = new ProductResModel
            {
                ProductName = model.ProductName,
                Description = model.Description,
                Price = model.Price,
                StockQuantity = model.StockQuantity
            };

            return Result<ProductResModel>.Success(resModel);

        }
        catch (Exception ex)
        {
            return Result<ProductResModel>.SystemError(ex.Message);
        }

    }

    public Result<List<ProductResModel>> GetAllProduct()
    {
        try
        {
            var models = _dbContext.TblProducts.Select(x => new ProductResModel
            {
                ProductName = x.ProductName,
                Description = x.Description,
                Price = x.Price,
                StockQuantity = x.StockQuantity
            }).ToList();

            if (models.Count == 0)
            {
                return Result<List<ProductResModel>>.NotFound("No products found");
            }

            return Result<List<ProductResModel>>.Success(models);
        }
        catch (Exception ex)
        {
            return Result<List<ProductResModel>>.SystemError(ex.Message);
        }

    }
    public async Task<Result<ProductResModel>> UpdateProductAsync(int productId, ProductUpdateReqModel reqModel)
    {
        try
        {
            var product = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);
            if (product == null)
            {
                return Result<ProductResModel>.NotFound("Product not found");
            }
            product.ProductName = reqModel.ProductName;
            product.Description = reqModel.Description;
            product.Price = reqModel.Price;
            product.StockQuantity = reqModel.StockQuantity;
            product.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
            var resModel = new ProductResModel
            {
                ProductName = product.ProductName,
                Description = product.Description,
                Price = product.Price,
                StockQuantity = product.StockQuantity
            };
            return Result<ProductResModel>.Success(resModel);
        }
        catch (Exception ex)
        {
            return Result<ProductResModel>.SystemError(ex.Message);
        }
    }

    public async Task<Result<string>> DeleteProductAsync(int productId)
    {
        try
        {
            var product = await _dbContext.TblProducts.FirstOrDefaultAsync(x => x.ProductId == productId);
            if (product == null)
            {
                return Result<string>.NotFound("Product not found");
            }
            _dbContext.TblProducts.Remove(product);
            await _dbContext.SaveChangesAsync();
            return Result<string>.Success("Product deleted successfully");
        }
        catch (Exception ex)
        {
            return Result<string>.SystemError(ex.Message);
        }
    }
}
