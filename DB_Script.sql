
CREATE DATABASE DB_PRODUCT;
GO

USE DB_PRODUCT;
GO

CREATE TABLE TBL_PRODUCT
(
    ProductID INT IDENTITY(1,1) PRIMARY KEY,
    ProductName NVARCHAR(150) NOT NULL,
    Description NVARCHAR(MAX) NULL,
    Price DECIMAL(18,2) NOT NULL,
    StockQuantity INT NOT NULL
        CONSTRAINT DF_Product_StockQuantity DEFAULT 0,

    ImageUrl NVARCHAR(1000) NULL,
    ImagePublicID NVARCHAR(255) NULL,

    IsActive BIT NOT NULL
        CONSTRAINT DF_Product_IsActive DEFAULT 1,

    CreatedAt DATETIME2 NOT NULL
        CONSTRAINT DF_Product_CreatedAt DEFAULT SYSDATETIME(),

    UpdatedAt DATETIME2 NULL,

    CONSTRAINT CK_Product_Price
        CHECK (Price >= 0),

    CONSTRAINT CK_Product_Stock
        CHECK (StockQuantity >= 0)
);
GO
