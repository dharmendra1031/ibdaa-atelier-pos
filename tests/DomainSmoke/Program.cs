using IbdaaAtelier.Web.Data;
using IbdaaAtelier.Web.Models.Catalog;
using IbdaaAtelier.Web.Models.Masters;
using IbdaaAtelier.Web.Models.Orders;
using IbdaaAtelier.Web.Models.Payments;
using IbdaaAtelier.Web.Models.Security;
using IbdaaAtelier.Web.Models.Registers;
using IbdaaAtelier.Web.Models.Printing;
using System.Security.Cryptography;
using IbdaaAtelier.Web.Services;
using IbdaaAtelier.Web.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

var connection = Environment.GetEnvironmentVariable("IBDAA_CI_CONNECTION");
if (string.IsNullOrWhiteSpace(connection))
    throw new InvalidOperationException("IBDAA_CI_CONNECTION is required for isolated integration tests.");

var settings = new SqlConnectionStringBuilder(connection);
if (!string.Equals(settings.InitialCatalog, "IBDAA_CI", StringComparison.Ordinal) ||
    !new[] { "127.0.0.1,14333", @"(localdb)\MSSQLLocalDB" }.Contains(settings.DataSource, StringComparer.OrdinalIgnoreCase))
    throw new InvalidOperationException("Integration tests are restricted to the local disposable IBDAA_CI database.");

var options = new DbContextOptionsBuilder<AtelierDbContext>()
    .UseSqlServer(connection)
    .Options;

await using var db = new AtelierDbContext(options);
Check(await db.Database.CanConnectAsync(), "SQL Server test database is unavailable.");
Check(!await db.Orders.AnyAsync(), "Expected a fresh isolated test database.");

var user = new ShopUser
{
    UserName = "ci_order_admin",
    Role = "Admin"
};
user.PasswordHash = new PasswordHasher<ShopUser>().HashPassword(user, "CiAdmin_Only_2026!");
var cashier = new ShopUser { UserName = "ci_cashier", Role = "Cashier" };
cashier.PasswordHash = new PasswordHasher<ShopUser>().HashPassword(cashier, "CiBrowser_Only_2026!");
var customer = new Customer
{
    Name = "Integration Customer",
    NameAr = "عميل اختبار التكامل",
    Mobile = "28881234"
};
var category = new ProductCategory { Name = "Integration Clothing", NameAr = "ملابس اختبار" };
var serviceCategory = new ServiceCategory { Name = "Integration Alterations", NameAr = "تعديلات اختبار" };

db.Users.Add(user);
db.Users.Add(cashier);
db.Customers.Add(customer);
db.ProductCategories.Add(category);
db.ServiceCategories.Add(serviceCategory);
db.ShopSettings.Add(new ShopSettings
{
    BusinessName = "Integration Test Atelier",
    BusinessNameAr = "مشغل اختبار",
    ReceiptFooter = "Thank you from TEST shop",
    RequireRegisterOpen = true
});
await db.SaveChangesAsync();

var product = new Product
{
    CategoryId = category.CategoryId,
    Name = "Integration Garment",
    NameAr = "ثوب اختبار",
    RegularPrice = 25.000m
};
var service = new AlterationService
{
    ServiceCategoryId = serviceCategory.ServiceCategoryId,
    Name = "Integration Hem",
    NameAr = "تقصير اختبار",
    Price = 2.500m
};
db.Products.Add(product);
db.AlterationServices.Add(service);
await db.SaveChangesAsync();

var userListResult = await new UsersController(db, new PasswordHasher<ShopUser>())
    .Index(CancellationToken.None, search: "ci_cashier", role: "Cashier",
        status: "active") as ViewResult;
Check(userListResult?.Model is List<ShopUser> filteredUsers &&
    filteredUsers.Count == 1 && filteredUsers[0].UserId == cashier.UserId,
    "User search, role or active filters returned incorrect results.");

var serviceListResult = await new ServicesController(db)
    .Index(null, categoryId: serviceCategory.ServiceCategoryId, status: "active",
        ct: CancellationToken.None) as ViewResult;
Check(serviceListResult?.Model is ServiceListPage filteredServices &&
    filteredServices.Services.Count == 1 &&
    filteredServices.Services[0].ServiceId == service.ServiceId,
    "Service category or status filter returned incorrect results.");

var inactiveServicesResult = await new ServicesController(db)
    .Index(null, status: "inactive", ct: CancellationToken.None) as ViewResult;
Check(inactiveServicesResult?.Model is ServiceListPage inactiveServices &&
    inactiveServices.Services.All(row => row.ServiceId != service.ServiceId),
    "Active service appears under inactive filter.");

Check(await db.Database.SqlQueryRaw<int>(
    "SELECT COUNT(*) AS Value FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.Products') AND name IN ('UX_Products_CategoryName','UX_Products_CategoryNameAr')").SingleAsync() == 2,
    "Product bilingual identity uniqueness indexes are missing.");
await using (var duplicateDb = new AtelierDbContext(options))
{
    duplicateDb.Products.Add(new Product
    {
        CategoryId = category.CategoryId, Name = product.Name, NameAr = "Other Arabic name",
        ProductType = product.ProductType, RegularPrice = 10m
    });
    await ExpectFailureAsync<DbUpdateException>(() => duplicateDb.SaveChangesAsync(),
        "Database accepted a duplicate product English name in its category.");
}
await using (var duplicateDb = new AtelierDbContext(options))
{
    duplicateDb.Products.Add(new Product
    {
        CategoryId = category.CategoryId, Name = "Different English name", NameAr = product.NameAr,
        ProductType = "Different type", RegularPrice = 10m
    });
    await ExpectFailureAsync<DbUpdateException>(() => duplicateDb.SaveChangesAsync(),
        "Database accepted a duplicate product Arabic name in its category.");
}
await using (var duplicateDb = new AtelierDbContext(options))
{
    duplicateDb.ProductCategories.Add(new ProductCategory
    {
        Name = "Different English name", NameAr = category.NameAr
    });
    await ExpectFailureAsync<DbUpdateException>(() => duplicateDb.SaveChangesAsync(),
        "Database accepted a duplicate category Arabic name.");
}

var size = new ProductSize { ProductId = product.ProductId, Name = "M" };
var color = new ProductColor { ProductId = product.ProductId, Name = "Blue", HexCode = "#0000FF" };
var chest = new MeasurementDefinition
{
    ProductId = product.ProductId,
    Name = "Chest",
    NameAr = "الصدر",
    Unit = "cm",
    IsRequired = true
};
db.ProductSizes.Add(size);
db.ProductColors.Add(color);
db.MeasurementDefinitions.Add(chest);
var inheritedChest = new MeasurementDefinition
{
    CategoryId = category.CategoryId,
    Name = "Chest",
    NameAr = "الصدر العام",
    Unit = "in",
    IsRequired = true
};
db.MeasurementDefinitions.Add(inheritedChest);
var fabric = new MeasurementDefinition
{
    ProductId = product.ProductId, Name = "Fabric note", NameAr = "Fabric note",
    Unit = "-", InputType = "text", IsRequired = true
};
db.MeasurementDefinitions.Add(fabric);
await db.SaveChangesAsync();

var visibleFields = MeasurementFields.Resolve(
    new[] { inheritedChest, chest }, product.ProductId, category.CategoryId);
Check(visibleFields.Count == 1 && visibleFields[0].MeasurementId == chest.MeasurementId,
    "Product-specific measurement must override an identically named category field.");

db.SizeGuides.Add(new SizeGuide
{
    SourceSlug = "integration-guide", ColumnsJson = "[\"M\"]",
    RowsJson = "[{\"label_en\":\"Chest\",\"values\":[\"100-110 cm\"]}]",
    IsDefault = true
});
await db.SaveChangesAsync();

var orders = new PosOrderService(db, new OrderLineBuilder(db));
var payments = new PaymentService(db);
var productResponse = await new PosController(db, orders, payments)
    .Product(product.ProductId, CancellationToken.None) as JsonResult;
Check(productResponse is not null, "POS product endpoint did not return product detail.");
using (var productJson = JsonDocument.Parse(JsonSerializer.Serialize(productResponse!.Value)))
{
    var detail = productJson.RootElement;
    Check(detail.GetProperty("Sizes").GetArrayLength() == 1 &&
        detail.GetProperty("Colors").GetArrayLength() == 1 &&
        detail.GetProperty("Measurements").GetArrayLength() == 2 &&
        detail.GetProperty("SizeGuide").GetProperty("Columns").GetArrayLength() == 1,
        "POS detail did not expose separate size, color, measurement and guide data.");
}
var refunds = new RefundService(db);
var statuses = new OrderStatusService(db);
var orderRequestId = await orders.ReserveAsync(user.UserId, CancellationToken.None);
Check(orderRequestId > 0, "Order request must have a numeric SQL identity.");

var orderForm = new OrderSaveForm
{
    RequestId = orderRequestId,
    CustomerId = customer.CustomerId,
    DeliveryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3).AddDays(1)),
    Items =
    [
        new OrderLineInput
        {
            ItemType = "Product",
            ItemId = product.ProductId,
            SizeId = size.SizeId,
            ColorId = color.ColorId,
            Quantity = 1,
            Measurements = [
                new OrderMeasurementInput { MeasurementId = chest.MeasurementId, Value = 102m },
                new OrderMeasurementInput { MeasurementId = fabric.MeasurementId, TextValue = "Soft cotton" }
            ]
        },
        new OrderLineInput { ItemType = "Service", ItemId = service.ServiceId, Quantity = 1 }
    ]
};
// The same server-side validation protects direct requests, not only POS controls.
var measurementInput = orderForm.Items[0].Measurements[0];
foreach (var invalidLength in new[] { 0m, -1m, 300.01m })
{
    measurementInput.Value = invalidLength;
    await ExpectFailureAsync<ArgumentException>(
        () => new OrderLineBuilder(db).BuildAsync(orderForm.Items, CancellationToken.None),
        "Invalid tailoring measurement was accepted.");
}
measurementInput.Value = 300m;
await new OrderLineBuilder(db).BuildAsync(orderForm.Items, CancellationToken.None);
measurementInput.Value = 102m;
var saved = await orders.SaveAsync(orderForm, user.UserId, CancellationToken.None);
Check(saved.OrderId > 0 && saved.Total == 27.500m && !saved.Replayed, "Order total or save is incorrect.");
Check(saved.OrderId > 0, "Invoice number must be a positive numeric ID.");

var ordersScreen = new OrdersController(db);
var openOrdersResult = await ordersScreen.Index(null, status: "New", payment: "unpaid",
    deliveryDate: orderForm.DeliveryDate, ct: CancellationToken.None) as ViewResult;
var openOrders = openOrdersResult?.Model as OrderListPage;
Check(openOrders is not null && openOrders.Orders.Any(o => o.OrderId == saved.OrderId),
    "Orders filters did not find the expected unpaid invoice.");

var customerOrders = (await ordersScreen.Index(null, customerId: customer.CustomerId,
    ct: CancellationToken.None) as ViewResult)?.Model as OrderListPage;
Check(customerOrders is not null && customerOrders.Orders.Any(o => o.OrderId == saved.OrderId),
    "Customer ID filter did not return the customer's invoice.");

var otherCustomerOrders = (await ordersScreen.Index(null, customerId: customer.CustomerId + 10000,
    ct: CancellationToken.None) as ViewResult)?.Model as OrderListPage;
Check(otherCustomerOrders is not null && otherCustomerOrders.Orders.Count == 0,
    "Customer ID filter leaked another customer's invoice.");

var overdueOrders = (await ordersScreen.Index(null, overdue: true,
    ct: CancellationToken.None) as ViewResult)?.Model as OrderListPage;
Check(overdueOrders is not null && overdueOrders.Orders.All(o => o.OrderId != saved.OrderId),
    "Overdue filter included an invoice whose delivery date is tomorrow.");

var paidOrdersResult = await ordersScreen.Index(null, payment: "paid",
    ct: CancellationToken.None) as ViewResult;
var paidOrders = paidOrdersResult?.Model as OrderListPage;
Check(paidOrders is not null && paidOrders.Orders.All(o => o.OrderId != saved.OrderId),
    "Paid filter incorrectly includes an unpaid invoice.");

var customerHistoryResult = await new CustomersController(db)
    .History(customer.CustomerId, CancellationToken.None) as ViewResult;
var customerHistory = customerHistoryResult?.Model as CustomerHistoryPage;
Check(customerHistory is not null && customerHistory.TotalOrders == 1 &&
    customerHistory.Orders.Any(o => o.Order.OrderId == saved.OrderId) &&
    customerHistory.Measurements.Any(m => m.OrderId == saved.OrderId && m.Name == "Chest"),
    "Customer history is missing the saved invoice or measurements.");

var printToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
var anotherToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
var terminal = new PrintTerminal
{
    Name = "Cashier PC",
    CashierUserId = cashier.UserId,
    TokenHash = Convert.ToHexString(SHA256.HashData(Convert.FromHexString(printToken)))
};
var anotherTerminal = new PrintTerminal
{
    Name = "Second PC",
    TokenHash = Convert.ToHexString(SHA256.HashData(Convert.FromHexString(anotherToken)))
};
db.PrintTerminals.AddRange(terminal, anotherTerminal);
await db.SaveChangesAsync();
Check(terminal.CashierUserId == cashier.UserId && anotherTerminal.CashierUserId is null,
    "Only the assigned cashier should own the printing terminal.");
Check(terminal.TerminalId > 0 && anotherTerminal.TerminalId > 0 &&
    terminal.TerminalId != anotherTerminal.TerminalId, "Printer terminal IDs must be numeric and unique.");

var queue = new PrintQueueService(db);
Check(await queue.AuthenticateAsync(terminal.TerminalId, printToken, CancellationToken.None),
    "Correct terminal token was rejected.");
Check(!await queue.AuthenticateAsync(terminal.TerminalId, anotherToken, CancellationToken.None),
    "A foreign terminal token was accepted.");
var image = new ProductImage { ProductId = product.ProductId,
    ImagePath = "/uploads/products/test/1.jpg", IsPrimary = true };
db.ProductImages.Add(image);
await db.SaveChangesAsync();
image.IsPrimary = false;
image.IsActive = false;
await db.SaveChangesAsync();
Check(await db.ProductImages.AnyAsync(i => i.ProductImageId == image.ProductImageId && !i.IsActive),
    "Removed product photograph must retain its numeric row ID.");

var productAdmin = new ProductsController(db);
var activeListingResult = await productAdmin.Index(null, categoryId: category.CategoryId,
    status: "active", ct: CancellationToken.None) as ViewResult;
var activeListing = activeListingResult?.Model as ProductListPage;
Check(activeListing is not null && activeListing.Products.Count == 1 &&
    activeListing.Products[0].ProductId == product.ProductId &&
    activeListing.Products[0].ImagePath is null,
    "Product filters or inactive image visibility are incorrect.");

var inactiveListingResult = await productAdmin.Index(null, status: "inactive",
    ct: CancellationToken.None) as ViewResult;
Check(inactiveListingResult?.Model is ProductListPage inactiveListing &&
    inactiveListing.Products.All(p => p.ProductId != product.ProductId),
    "Active product incorrectly appears in inactive filter.");

var activePhoto = new ProductImage
{
    ProductId = product.ProductId, ImagePath = "/uploads/products/test/2.jpg",
    IsPrimary = true, IsActive = true
};
db.ProductImages.Add(activePhoto);
await db.SaveChangesAsync();
var photographed = (await productAdmin.Index(null, categoryId: category.CategoryId,
    ct: CancellationToken.None) as ViewResult)?.Model as ProductListPage;
Check(photographed?.Products.Single(p => p.ProductId == product.ProductId).ImagePath ==
    activePhoto.ImagePath, "Product list did not show the active primary photograph.");

var printJob = await queue.QueueAsync(saved.OrderId, terminal.TerminalId, CancellationToken.None);
Check(printJob.PrintJobId > 0 && printJob.Status == "Pending", "Print job was not queued.");
var pendingOverview = await queue.GetOverviewAsync(CancellationToken.None);
Check(pendingOverview.Counters.Single(c => c.TerminalId == terminal.TerminalId).Pending == 1 &&
    pendingOverview.RecentJobs.Any(j => j.PrintJobId == printJob.PrintJobId),
    "Printer dashboard did not show the pending job.");
Check((await queue.QueueAsync(saved.OrderId, terminal.TerminalId, CancellationToken.None)).PrintJobId ==
    printJob.PrintJobId, "Repeated save queued a duplicate print.");
Check((await queue.ClaimAsync(terminal.TerminalId, CancellationToken.None))?.PrintJobId ==
    printJob.PrintJobId, "Agent could not claim its job.");
Check(await queue.ClaimAsync(terminal.TerminalId, CancellationToken.None) is null,
    "A claimed print job was delivered twice.");
Check(await queue.GetClaimedAsync(anotherTerminal.TerminalId, printJob.PrintJobId, 1, CancellationToken.None)
    is null, "Another terminal accessed a print job.");
Check(!await queue.CompleteAsync(anotherTerminal.TerminalId, printJob.PrintJobId, 1, true, null,
    CancellationToken.None), "Another terminal completed a print job.");
Check(await queue.CompleteAsync(terminal.TerminalId, printJob.PrintJobId, 1, true, null,
    CancellationToken.None), "Agent result was not recorded.");
Check((await queue.QueueAsync(saved.OrderId, terminal.TerminalId, CancellationToken.None)).Status ==
    "Completed", "Completed print job was automatically queued again.");

var failedJob = await queue.QueueAsync(saved.OrderId, anotherTerminal.TerminalId, CancellationToken.None);
await queue.ClaimAsync(anotherTerminal.TerminalId, CancellationToken.None);
Check(await queue.CompleteAsync(anotherTerminal.TerminalId, failedJob.PrintJobId, 1, false, "Paper out",
    CancellationToken.None), "Printer failure was not recorded.");
var failedOverview = await queue.GetOverviewAsync(CancellationToken.None);
Check(failedOverview.Counters.Single(c => c.TerminalId == anotherTerminal.TerminalId).Failed == 1 &&
    failedOverview.RecentJobs.Any(j => j.PrintJobId == failedJob.PrintJobId && j.ErrorMessage == "Paper out"),
    "Printer dashboard did not show the failed job and error.");
Check((await queue.QueueAsync(saved.OrderId, anotherTerminal.TerminalId, CancellationToken.None)).Status ==
    "Pending", "An explicit retry did not reset the failed job.");
Check((await queue.ClaimAsync(anotherTerminal.TerminalId, CancellationToken.None))?.Attempts == 2,
    "Print retry did not track attempts.");
var printingOverview = await queue.GetOverviewAsync(CancellationToken.None);
Check(printingOverview.Counters.Single(c => c.TerminalId == anotherTerminal.TerminalId).Printing == 1,
    "Printer dashboard did not show the processing job.");
failedJob.StartedAtUtc = DateTime.UtcNow.AddMinutes(-4);
await db.SaveChangesAsync();
var staleOverview = await queue.GetOverviewAsync(CancellationToken.None);
Check(staleOverview.Counters.Single(c => c.TerminalId == anotherTerminal.TerminalId).NeedsReview == 1 &&
    PrintQueueService.DisplayStatus(staleOverview.RecentJobs.Single(j =>
        j.PrintJobId == failedJob.PrintJobId)) == "NeedsReview",
    "Printer dashboard must flag a stale processing job for review.");

var duplicateOrder = await orders.SaveAsync(orderForm, user.UserId, CancellationToken.None);
Check(duplicateOrder.Replayed && duplicateOrder.OrderId == saved.OrderId, "Retry created a second order.");
Check(await db.Orders.CountAsync() == 1 && await db.OrderItems.CountAsync() == 2,
    "Order retry changed persisted item count.");
Check(await db.OrderItemMeasurements.CountAsync() == 2 &&
    await db.OrderItems.AnyAsync(i => i.ColorName == "Blue") &&
    await db.OrderItemMeasurements.AnyAsync(m => m.TextValue == "Soft cotton"),
    "Item-specific measurement snapshot is missing.");
Check(await db.OrderInvoiceSnapshots.AnyAsync(s =>
    s.OrderId == saved.OrderId && s.ReceiptFooter == "Thank you from TEST shop"),
    "Invoice branding and thank-you message snapshot is missing.");

var changedSettings = await db.ShopSettings.SingleAsync();
changedSettings.ReceiptFooter = "Later settings message";
await db.SaveChangesAsync();
Check(await db.OrderInvoiceSnapshots.AnyAsync(s =>
    s.OrderId == saved.OrderId && s.ReceiptFooter == "Thank you from TEST shop"),
    "Updating settings modified an existing invoice footer.");

await ExpectFailureAsync<InvalidOperationException>(async () =>
{
    var changed = new OrderSaveForm
    {
        RequestId = orderForm.RequestId,
        CustomerId = orderForm.CustomerId,
        DeliveryDate = orderForm.DeliveryDate,
        Items = [new OrderLineInput { ItemType = "Service", ItemId = service.ServiceId, Quantity = 1 }]
    };
    await orders.SaveAsync(changed, user.UserId, CancellationToken.None);
}, "A reused order request accepted a changed payload.");

var withoutRegister = await payments.PrepareAsync(saved.OrderId, user.UserId, CancellationToken.None);
await ExpectFailureAsync<InvalidOperationException>(() =>
    payments.SaveAsync(new PaymentForm
    {
        RequestId = withoutRegister.Form.RequestId,
        OrderId = saved.OrderId,
        Lines = [new PaymentLine { Method = "Cash", Amount = 1.000m }]
    }, user.UserId, CancellationToken.None), "Payment was accepted without the required open register.");

var register = new CashRegisterService(db);
var sessionId = await register.OpenAsync(5.000m, user.UserId, CancellationToken.None);
Check(sessionId > 0, "Cash register did not receive numeric identity.");
Check(await register.OpenAsync(9.000m, user.UserId, CancellationToken.None) == sessionId,
    "A second register was opened while one was already active.");

var expenseRequestCount = await db.CashExpenseRequests.CountAsync();
await register.GetPageAsync(CancellationToken.None);
await register.GetPageAsync(CancellationToken.None);
Check(await db.CashExpenseRequests.CountAsync() == expenseRequestCount,
    "Opening or refreshing the register page created expense requests.");

var firstPayment = await payments.PrepareAsync(saved.OrderId, user.UserId, CancellationToken.None);
var splitForm = new PaymentForm
{
    RequestId = firstPayment.Form.RequestId,
    OrderId = saved.OrderId,
    Lines =
    [
        new PaymentLine { Method = "Cash", Amount = 10.000m, Tendered = 12.000m },
        new PaymentLine { Method = "KNET", Amount = 10.000m, Tendered = 10.000m }
    ]
};
var split = await payments.SaveAsync(splitForm, user.UserId, CancellationToken.None);
Check(split.Received == 20.000m && split.Balance == 7.500m && !split.Replayed,
    "Split payment, cash change or advance balance is wrong.");

var splitRetry = await payments.SaveAsync(splitForm, user.UserId, CancellationToken.None);
Check(splitRetry.Replayed && splitRetry.BatchId == split.BatchId, "Split payment retry was not idempotent.");
Check(await db.OrderPayments.CountAsync() == 2 && await db.PaymentBatches.CountAsync() == 1,
    "Split payment retry generated duplicate ledger records.");
Check(await db.OrderPayments.Where(p => p.Method == "Cash")
    .Select(p => p.Change).SingleAsync() == 2.000m, "Cash change must not be counted as revenue.");

await ExpectFailureAsync<InvalidOperationException>(() =>
    payments.SaveAsync(new PaymentForm
    {
        RequestId = splitForm.RequestId,
        OrderId = splitForm.OrderId,
        Lines = [new PaymentLine { Method = "Cash", Amount = 11.000m, Tendered = 11.000m }]
    }, user.UserId, CancellationToken.None), "Payment request accepted a different retry amount.");

var secondPayment = await payments.PrepareAsync(saved.OrderId, user.UserId, CancellationToken.None);
Check(secondPayment.PreviousPayments.Count == 2 &&
      secondPayment.PreviousPayments[0].Method == "Cash" &&
      secondPayment.PreviousPayments[0].Change == 2.000m &&
      secondPayment.PreviousPayments[1].Method == "KNET" &&
      secondPayment.Paid == 20.000m && secondPayment.Balance == 7.500m &&
      secondPayment.Refunded == 0m,
    "Returning customer did not see original invoice payment history and correct balance.");
await ExpectFailureAsync<InvalidOperationException>(() =>
    payments.SaveAsync(new PaymentForm
    {
        RequestId = secondPayment.Form.RequestId,
        OrderId = saved.OrderId,
        Lines = [new PaymentLine { Method = "Cash", Amount = 7.501m }]
    }, user.UserId, CancellationToken.None), "Payment above outstanding balance was accepted.");

var finalPayment = await payments.SaveAsync(new PaymentForm
{
    RequestId = secondPayment.Form.RequestId,
    OrderId = saved.OrderId,
    Lines = [new PaymentLine { Method = "Cash", Amount = 7.500m }]
}, user.UserId, CancellationToken.None);
Check(finalPayment.Balance == 0m && await payments.GetPaidAsync(saved.OrderId, CancellationToken.None) == 27.500m,
    "Full payment did not close the outstanding balance.");

var fullyPaidResult = await ordersScreen.Index(null, payment: "paid",
    ct: CancellationToken.None) as ViewResult;
var fullyPaidOrders = fullyPaidResult?.Model as OrderListPage;
Check(fullyPaidOrders is not null && fullyPaidOrders.Orders.Any(o => o.OrderId == saved.OrderId),
    "Paid filter does not include the settled invoice.");

var refundRequest = await refunds.PrepareAsync(saved.OrderId, user.UserId, CancellationToken.None);
var refundForm = new RefundForm
{
    RequestId = refundRequest.Form.RequestId,
    OrderId = saved.OrderId,
    Method = "Cash",
    Amount = 4.000m,
    Reason = "Customer-approved refund for test item"
};
var refund = await refunds.SaveAsync(refundForm, user.UserId, CancellationToken.None);
Check(refund.Refunded == 4.000m && !refund.Replayed, "Refund was not saved.");
var refundRetry = await refunds.SaveAsync(refundForm, user.UserId, CancellationToken.None);
Check(refundRetry.Replayed && refundRetry.RefundId == refund.RefundId,
    "Refund retry created a second refund.");
Check(await db.OrderRefunds.CountAsync() == 1 &&
      await payments.GetPaidAsync(saved.OrderId, CancellationToken.None) == 23.500m,
    "Net paid amount after refund is incorrect.");

await ExpectFailureAsync<InvalidOperationException>(() =>
    statuses.ChangeAsync(new OrderStatusForm
    {
        OrderId = saved.OrderId,
        Status = "Cancelled",
        Remarks = "Attempt to cancel a partially paid order"
    }, user.UserId, CancellationToken.None), "Paid order was cancelled without full refund.");

await statuses.ChangeAsync(new OrderStatusForm
{
    OrderId = saved.OrderId, Status = "Confirmed"
}, user.UserId, CancellationToken.None);
Check(await db.OrderStatusHistory.CountAsync(x => x.OrderId == saved.OrderId) == 2,
    "Order status transition was not audited.");

Check(await db.OrderPayments.CountAsync(p => p.RegisterSessionId == sessionId) == 3 &&
      await db.OrderRefunds.CountAsync(r => r.RegisterSessionId == sessionId) == 1,
    "Payments or refunds were not linked to the open register.");

var expenseId = await register.ReserveExpenseAsync(sessionId, user.UserId, CancellationToken.None);
var expenseForm = new CashExpenseForm
{
    SessionId = sessionId,
    RequestId = expenseId,
    Amount = 1.000m,
    Reason = "Approved courier cash expense for test"
};
Check(!await register.AddExpenseAsync(expenseForm, user.UserId, CancellationToken.None),
    "Cash expense was not recorded.");
Check(await register.AddExpenseAsync(expenseForm, user.UserId, CancellationToken.None) &&
    await db.CashExpenses.CountAsync() == 1,
    "Cash expense retry created a duplicate expense.");

var closing = await register.CloseAsync(sessionId, 18.000m, user.UserId, CancellationToken.None);
Check(!closing.Replayed && closing.Expected == 17.500m && closing.Difference == 0.500m,
    "Cash register closing reconciliation was incorrect.");
Check((await register.CloseAsync(sessionId, 18.000m, user.UserId, CancellationToken.None)).Replayed,
    "Identical closing retry was not idempotent.");
await ExpectFailureAsync<InvalidOperationException>(() =>
    register.CloseAsync(sessionId, 18.500m, user.UserId, CancellationToken.None),
    "Different cash count was accepted after closing.");

await register.ApproveAsync(sessionId, user.UserId, CancellationToken.None);
Check(await db.CashRegisterSessions.AnyAsync(s =>
    s.SessionId == sessionId && s.ApprovedAtUtc.HasValue),
    "Manager approval did not persist.");

var postClosing = await payments.PrepareAsync(saved.OrderId, user.UserId, CancellationToken.None);
await ExpectFailureAsync<InvalidOperationException>(() =>
    payments.SaveAsync(new PaymentForm
    {
        RequestId = postClosing.Form.RequestId,
        OrderId = saved.OrderId,
        Lines = [new PaymentLine { Method = "Cash", Amount = 4.000m }]
    }, user.UserId, CancellationToken.None),
    "Payment was accepted after the required register was closed.");

var discountRequestId = await orders.ReserveAsync(user.UserId, CancellationToken.None);
var discountedForm = new OrderSaveForm
{
    RequestId = discountRequestId,
    CustomerId = customer.CustomerId,
    DeliveryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3).AddDays(1)),
    DiscountAmount = 1.000m,
    Items = [new OrderLineInput { ItemType = "Service", ItemId = service.ServiceId, Quantity = 1 }]
};
await ExpectFailureAsync<InvalidOperationException>(() =>
    orders.SaveAsync(discountedForm, user.UserId, CancellationToken.None),
    "POS discount was accepted while the setting was disabled.");
changedSettings.EnablePosDiscount = true;
await db.SaveChangesAsync();
var discounted = await orders.SaveAsync(discountedForm, user.UserId, CancellationToken.None);
Check(discounted.Total == 1.500m &&
    await db.Orders.AnyAsync(o => o.OrderId == discounted.OrderId &&
        o.Subtotal == 2.500m && o.DiscountAmount == 1.000m && o.Total == 1.500m),
    "Discounted order totals did not persist or reconcile.");
Check((await payments.PrepareAsync(discounted.OrderId, user.UserId, CancellationToken.None)).Balance == 1.500m,
    "Payment balance did not use the discounted total.");

Console.WriteLine("Domain integration passed: orders, discounts, payments, refunds, status history and cash register.");

static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static async Task ExpectFailureAsync<T>(Func<Task> action, string message) where T : Exception
{
    try
    {
        await action();
    }
    catch (T)
    {
        return;
    }

    throw new Exception(message);
}
