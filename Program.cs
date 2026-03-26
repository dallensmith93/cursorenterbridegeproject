using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient();

var app = builder.Build();

const string ApiBase = "https://api.casestudy.enterbridge.com";
var dbPath = Path.Combine(app.Environment.ContentRootPath, "orders.db");
InitializeDatabase(dbPath);

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/products", async (IHttpClientFactory factory, string? category, string? sortBy, int page = 1, int pageSize = 100) =>
{
    var query = new Dictionary<string, string?>
    {
        ["category"] = category,
        ["sortBy"] = sortBy,
        ["page"] = page.ToString(),
        ["pageSize"] = pageSize.ToString()
    };

    var url = QueryHelpers.AddQueryString($"{ApiBase}/api/products", query!);
    var response = await factory.CreateClient().GetFromJsonAsync<object>(url);
    return Results.Ok(response);
});

app.MapGet("/api/prices", async (IHttpClientFactory factory, int productId, DateOnly? startDate, DateOnly? endDate) =>
{
    var query = new Dictionary<string, string?>
    {
        ["productId"] = productId.ToString(),
        ["startDate"] = startDate?.ToString("yyyy-MM-dd"),
        ["endDate"] = endDate?.ToString("yyyy-MM-dd")
    };

    var url = QueryHelpers.AddQueryString($"{ApiBase}/api/prices", query!);
    var response = await factory.CreateClient().GetFromJsonAsync<object>(url);
    return Results.Ok(response);
});

app.MapGet("/api/price-movement/{productId:int}", async (IHttpClientFactory factory, int productId) =>
{
    var end = DateOnly.FromDateTime(DateTime.UtcNow);
    var start = end.AddDays(-84);
    var query = new Dictionary<string, string?>
    {
        ["productId"] = productId.ToString(),
        ["startDate"] = start.ToString("yyyy-MM-dd"),
        ["endDate"] = end.ToString("yyyy-MM-dd")
    };

    var url = QueryHelpers.AddQueryString($"{ApiBase}/api/prices", query!);
    var prices = await factory.CreateClient().GetFromJsonAsync<List<PricePoint>>(url) ?? [];
    prices = prices.OrderBy(p => p.EffectiveDate).ToList();

    if (prices.Count < 2)
    {
        return Results.Ok(new
        {
            productId,
            message = "Not enough data for movement."
        });
    }

    var first = prices.First().Price;
    var last = prices.Last().Price;
    var percent = first == 0 ? 0 : Math.Round(((last - first) / first) * 100, 2);

    return Results.Ok(new
    {
        productId,
        windowDays = 84,
        firstPrice = first,
        latestPrice = last,
        movementPercent = percent
    });
});

app.MapGet("/api/orders", () =>
{
    using var conn = new SqliteConnection($"Data Source={dbPath}");
    conn.Open();

    var cmd = conn.CreateCommand();
    cmd.CommandText = @"
SELECT o.Id, o.SubmittedBy, o.CreatedUtc,
       i.Id as ItemId, i.ProductId, i.ProductName, i.Quantity, i.UnitPriceAtOrder, i.Status, i.ForemanNote
FROM Orders o
LEFT JOIN OrderItems i ON i.OrderId = o.Id
ORDER BY o.Id DESC, i.Id ASC;";

    using var reader = cmd.ExecuteReader();
    var orders = new Dictionary<int, OrderDto>();

    while (reader.Read())
    {
        var orderId = reader.GetInt32(0);
        if (!orders.TryGetValue(orderId, out var order))
        {
            order = new OrderDto
            {
                Id = orderId,
                SubmittedBy = reader.GetString(1),
                CreatedUtc = reader.GetString(2),
                Items = []
            };
            orders[orderId] = order;
        }

        if (!reader.IsDBNull(3))
        {
            order.Items.Add(new OrderItemDto
            {
                Id = reader.GetInt32(3),
                ProductId = reader.GetInt32(4),
                ProductName = reader.GetString(5),
                Quantity = reader.GetDouble(6),
                UnitPriceAtOrder = reader.GetDecimal(7),
                Status = reader.GetString(8),
                ForemanNote = reader.IsDBNull(9) ? null : reader.GetString(9)
            });
        }
    }

    return Results.Ok(orders.Values);
});

app.MapPost("/api/orders", (CreateOrderRequest request) =>
{
    if (string.IsNullOrWhiteSpace(request.SubmittedBy) || request.Items.Count == 0)
    {
        return Results.BadRequest(new { error = "SubmittedBy and at least one item are required." });
    }

    using var conn = new SqliteConnection($"Data Source={dbPath}");
    conn.Open();
    using var tx = conn.BeginTransaction();

    var insertOrder = conn.CreateCommand();
    insertOrder.Transaction = tx;
    insertOrder.CommandText = "INSERT INTO Orders (SubmittedBy, CreatedUtc) VALUES ($user, $created); SELECT last_insert_rowid();";
    insertOrder.Parameters.AddWithValue("$user", request.SubmittedBy.Trim());
    insertOrder.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
    var orderId = Convert.ToInt32((long)(insertOrder.ExecuteScalar() ?? 0));

    foreach (var item in request.Items)
    {
        var insertItem = conn.CreateCommand();
        insertItem.Transaction = tx;
        insertItem.CommandText = @"
INSERT INTO OrderItems (OrderId, ProductId, ProductName, Quantity, UnitPriceAtOrder, Status, ForemanNote)
VALUES ($orderId, $productId, $name, $qty, $price, 'Pending', null);";
        insertItem.Parameters.AddWithValue("$orderId", orderId);
        insertItem.Parameters.AddWithValue("$productId", item.ProductId);
        insertItem.Parameters.AddWithValue("$name", item.ProductName);
        insertItem.Parameters.AddWithValue("$qty", item.Quantity);
        insertItem.Parameters.AddWithValue("$price", item.UnitPriceAtOrder);
        insertItem.ExecuteNonQuery();
    }

    tx.Commit();
    return Results.Ok(new { orderId });
});

app.MapPut("/api/order-items/{itemId:int}/review", (int itemId, ReviewItemRequest request) =>
{
    using var conn = new SqliteConnection($"Data Source={dbPath}");
    conn.Open();

    var cmd = conn.CreateCommand();
    cmd.CommandText = @"
UPDATE OrderItems
SET Quantity = COALESCE($qty, Quantity),
    Status = $status,
    ForemanNote = $note
WHERE Id = $id;";
    cmd.Parameters.AddWithValue("$id", itemId);
    cmd.Parameters.AddWithValue("$qty", (object?)request.Quantity ?? DBNull.Value);
    cmd.Parameters.AddWithValue("$status", request.Status);
    cmd.Parameters.AddWithValue("$note", (object?)request.ForemanNote ?? DBNull.Value);
    var changed = cmd.ExecuteNonQuery();

    return changed == 0 ? Results.NotFound() : Results.Ok(new { updated = true });
});

app.Run();

static void InitializeDatabase(string dbPath)
{
    using var conn = new SqliteConnection($"Data Source={dbPath}");
    conn.Open();

    var cmd = conn.CreateCommand();
    cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS Orders (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    SubmittedBy TEXT NOT NULL,
    CreatedUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS OrderItems (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    OrderId INTEGER NOT NULL,
    ProductId INTEGER NOT NULL,
    ProductName TEXT NOT NULL,
    Quantity REAL NOT NULL,
    UnitPriceAtOrder REAL NOT NULL,
    Status TEXT NOT NULL DEFAULT 'Pending',
    ForemanNote TEXT NULL,
    FOREIGN KEY(OrderId) REFERENCES Orders(Id)
);";
    cmd.ExecuteNonQuery();
}

record PricePoint(int ProductId, decimal Price, DateOnly EffectiveDate);

class CreateOrderRequest
{
    public string SubmittedBy { get; set; } = "";
    public List<CreateOrderItemRequest> Items { get; set; } = [];
}

class CreateOrderItemRequest
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public double Quantity { get; set; }
    public decimal UnitPriceAtOrder { get; set; }
}

class ReviewItemRequest
{
    public double? Quantity { get; set; }
    public string Status { get; set; } = "Pending";
    public string? ForemanNote { get; set; }
}

class OrderDto
{
    public int Id { get; set; }
    public string SubmittedBy { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public List<OrderItemDto> Items { get; set; } = [];
}

class OrderItemDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public double Quantity { get; set; }
    public decimal UnitPriceAtOrder { get; set; }
    public string Status { get; set; } = "";
    public string? ForemanNote { get; set; }
}
