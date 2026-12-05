using MongoDB.Driver;
using System.Net;
using System.Text;
using System.Text.Json;
using E_Commerce_Project.Data;
using E_Commerce_Project.Models;
using E_Commerce_Project.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

var testUri = Environment.GetEnvironmentVariable("MONGODB_TEST_URI") ?? "mongodb://localhost:27017/?replicaSet=rs0";
var databaseName = "ECommerce_Test_" + Guid.NewGuid().ToString("N");
var databaseConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
    ["MongoDB:ConnectionString"] = testUri, ["MongoDB:DatabaseName"] = databaseName
}).Build();
var context = new MongoContext(databaseConfig);
context.Initialize();
try
{
var store = new MongoStore(context);
var seed = store.Seed("CampusDemo!2026", new PasswordHasher<ApplicationUser>());
Assert(seed.UsersAdded == 10 && seed.ProductsAdded == 50, "Seed inserts exactly 10 users and 50 products");
var repeat = store.Seed("DifferentPassword!2026", new PasswordHasher<ApplicationUser>());
Assert(repeat.UsersAdded == 0 && repeat.ProductsAdded == 0, "Seed rerun inserts no duplicates");
Assert(store.Users().Count == 10 && store.AllProducts().Count == 50, "Sample record counts");
var seedBuyer = store.UserById("buyer-1")!;
Assert(new PasswordHasher<ApplicationUser>().VerifyHashedPassword(seedBuyer, seedBuyer.PasswordHash, "CampusDemo!2026") != PasswordVerificationResult.Failed,
    "Seed rerun preserves existing password");
var handler = new FakeStripe();
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Payments:Mode"] = "Stripe",
    ["Stripe:PublishableKey"] = "pk_test_fake",
    ["Stripe:SecretKey"] = "sk_test_local_fake_not_a_real_key",
    ["Payments:BaseUrl"] = "http://localhost:5080"
}).Build();
var service = new StripePayments(new HttpClient(handler), config, store);
store.Quantity("buyer-1", "notebook", 2);
var order = store.BeginOrder("buyer-1", "Stripe");
handler.Order = order;
var url = await service.Create(order);
Assert(url == "/Checkout/Payment/" + order.Id, "Local embedded payment page");
Assert(handler.CreateBody.Contains("unit_amount%5D=800") && handler.CreateBody.Contains("quantity%5D=2"), "Server-calculated amount and quantity");
Assert(handler.Key == "campus-" + order.Id, "Stable idempotency key");
order = store.GetOrder(order.Id)!;
Assert(handler.CreateBody.Contains("ui_mode=embedded") && handler.CreateBody.Contains("return_url="), "Embedded Stripe request");
Assert(await service.ClientSecret(order) == "cs_test_secret", "Embedded client secret retrieval");
await service.Refresh(order);
Assert(store.GetOrder(order.Id)!.PaymentStatus == "Pending", "Unpaid session remains pending");
handler.Amount = 1;
await Throws(() => service.Refresh(order));
Assert(store.GetOrder(order.Id)!.PaymentStatus == "Pending", "Wrong amount rejected");
handler.Amount = null;
handler.Live = true;
await Throws(() => service.Refresh(order));
handler.Live = false;
handler.Paid = true;
await service.Refresh(order);
await service.Refresh(order);
Assert(store.GetOrder(order.Id)!.PaymentStatus == "Paid", "Verified paid session");
Assert((await store.GetByIdAsync("notebook"))!.Stock == 28, "Repeated verification does not reduce stock again");
store.Quantity("buyer-1", "pens", 3);
order = store.BeginOrder("buyer-1", "Stripe");
handler.Order = order;
handler.Paid = false;
await service.Create(order);
await service.Cancel(store.GetOrder(order.Id)!);
Assert(store.GetOrder(order.Id)!.PaymentStatus == "Cancelled", "Remote expiration cancels order");
Assert((await store.GetByIdAsync("pens"))!.Stock == 25, "Cancellation restores stock");
Console.WriteLine("PASS: mocked Stripe request, idempotency key, amount verification, live-mode rejection, unpaid/paid status, repeated verification, remote expiration and stock release.");

var hasher = new PasswordHasher<ApplicationUser>();
var user = store.UserById("buyer-1")!;
var stamp = user.SecurityStamp;
var first = store.IssuePasswordReset(user.Id)!;
var second = store.IssuePasswordReset(user.Id)!;
Assert(!store.ResetPassword(user.Id, first, "NewPassword!2026", hasher), "Older reset token rejected");
Assert(!store.ResetPassword(user.Id, "invalid", "NewPassword!2026", hasher), "Invalid token rejected");
Assert(store.ResetPassword(user.Id, second, "NewPassword!2026", hasher), "Valid reset accepted");
Assert(!store.ResetPassword(user.Id, second, "OtherPassword!2026", hasher), "Token replay rejected");
user = store.UserById(user.Id)!;
Assert(user.SecurityStamp != stamp, "Old sessions invalidated");
Assert(hasher.VerifyHashedPassword(user, user.PasswordHash, "NewPassword!2026") != PasswordVerificationResult.Failed, "New password works");
Assert(hasher.VerifyHashedPassword(user, user.PasswordHash, "CampusDemo!2026") == PasswordVerificationResult.Failed, "Old password rejected");
var suspended = store.IssuePasswordReset("seller-1")!;
store.SetActive("admin-1", "seller-1", false);
Assert(!store.ResetPassword("seller-1", suspended, "NewPassword!2026", hasher), "Suspended account cannot reset");
Assert(store.IssuePasswordReset("missing") == null, "Unknown account has no token");
var revoked = store.IssuePasswordReset(user.Id)!;
store.RevokeReset(user.Id, revoked);
Assert(!store.ResetPassword(user.Id, revoked, "NewPassword!2026", hasher), "Failed email token revoked");
var emailHandler = new FakeEmail();
var emailConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
    ["Email:ApiKey"] = "re_fake", ["Email:From"] = "Campus <test@example.com>", ["Payments:BaseUrl"] = "http://localhost:5080"
}).Build();
await new RecoveryEmail(new HttpClient(emailHandler), emailConfig).Send("student@example.com", user.Id, second);
Assert(emailHandler.Body.Contains("student@example.com") && emailHandler.Body.Contains("/Account/ResetPassword?userId="), "Real email API payload and reset link");
Assert(emailHandler.Auth == "Bearer re_fake", "Email provider authentication");
Console.WriteLine("PASS: password reset, single-use, replacement, revocation, password hashing, security stamp, suspension, email API payload.");

var clock = new TestClock();
var expiryStore = new MongoStore(context, clock);
var expiredToken = expiryStore.IssuePasswordReset("buyer-1")!;
clock.Now = clock.Now.AddMinutes(21);
Assert(!expiryStore.ResetPassword("buyer-1", expiredToken, "NewPassword!2026", hasher), "Expired token rejected");
Console.WriteLine("PASS: reset token expires after 20 minutes.");

// Fresh client/context reads persisted records, rather than shared object references.
var reopened = new MongoStore(new MongoContext(databaseConfig));
Assert(reopened.Users().Count == 10 && reopened.GetOrder(order.Id) != null, "Data survives new Mongo client/store");
Assert(reopened.Logs().Count > 0, "Audit entries persisted");
var bson = context.Database.GetCollection<MongoDB.Bson.BsonDocument>("Products").Find(new MongoDB.Bson.BsonDocument("_id", "notebook")).First();
Assert(bson["Price"].BsonType == MongoDB.Bson.BsonType.Decimal128, "Money stored as Decimal128");
store.SetActive("admin-1", "seller-1", true);
var p = await store.GetByIdAsync("notebook");
store.SaveProduct("seller-1", new E_Commerce_Project.ViewModels.ProductForm { Id = "notebook", Name = "Notebook", Description = "Test", Category = "Stationery", Price = 8m, Stock = 1 }, p!.ImageUrl);
store.Quantity("buyer-2", "notebook", 1);
store.Quantity("buyer-3", "notebook", 1);
var competitors = await Task.WhenAll(new[] { "buyer-2", "buyer-3" }.Select(b => Task.Run(() =>
{
    try { return new MongoStore(new MongoContext(databaseConfig)).BeginOrder(b, "Demo"); }
    catch (InvalidOperationException) { return null; }
})));
Assert(competitors.Count(o => o != null) == 1, "Concurrent checkout never oversells last item");
var winner = competitors.Single(o => o != null)!;
Assert((await store.GetByIdAsync("notebook"))!.Stock == 0, "One item reserved");
await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => new MongoStore(new MongoContext(databaseConfig)).Cancel(winner.Id))));
Assert((await store.GetByIdAsync("notebook"))!.Stock == 1, "Concurrent repeated cancellation releases stock once");
var replayToken = store.IssuePasswordReset("buyer-4")!;
var replayResults = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
    new MongoStore(new MongoContext(databaseConfig)).ResetPassword("buyer-4", replayToken, "UpdatedPassword!2026", hasher))));
Assert(replayResults.Count(x => x) == 1, "Concurrent token replay succeeds once");
var duplicateUsers = await Task.WhenAll(Enumerable.Range(0, 2).Select(i => Task.Run(() =>
    new MongoStore(new MongoContext(databaseConfig)).Register(new ApplicationUser {
        Email = i == 0 ? "duplicate@example.com" : "DUPLICATE@example.com", FullName = "Duplicate", PasswordHash = "test", Role = Roles.Buyer }))));
Assert(duplicateUsers.Count(x => x) == 1, "Concurrent case-insensitive email uniqueness");
// Failed multi-product checkout rolls back reservations and preserves the cart.
store.Quantity("buyer-5", "notebook", 1);
store.Quantity("buyer-5", "pens", 1);
store.Visibility("admin-1", "pens", false);
try { store.BeginOrder("buyer-5", "Demo"); throw new Exception("Expected unavailable product rejection"); }
catch (InvalidOperationException) { }
Assert((await store.GetByIdAsync("notebook"))!.Stock == 1 && store.Cart("buyer-5").Count == 2,
    "Failed checkout rolls back stock and cart changes");
Console.WriteLine("PASS: MongoDB seed idempotency, persistence, Decimal128, concurrent stock/cancellation/token/email checks, transaction rollback.");
}
finally
{
    // Only the unique database created by this test is removed, never the configured app database.
    context.Client.DropDatabase(databaseName);
}

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}
static async Task Throws(Func<Task> action)
{
    try
    {
        await action();
    }
    catch (InvalidOperationException) { return; }
    throw new Exception("Expected verification rejection");
}
sealed class FakeStripe : HttpMessageHandler
{
    public Order Order { get; set; } = null!;
    public string CreateBody { get; private set; } = "";
    public string Key { get; private set; } = "";
    public long? Amount
    {
        get; set;
    }
    public bool Live
    {
        get; set;
    }
    public bool Paid
    {
        get; set;
    }
    private bool expired;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsolutePath.EndsWith("/expire"))
            expired = true;
        else if (request.Method == HttpMethod.Post)
        {
            expired = false;
            CreateBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            Key = request.Headers.GetValues("Idempotency-Key").Single();
        }
        var body = JsonSerializer.Serialize(new
        {
            id = "cs_test_" + Order.Id,
            url = "https://checkout.stripe.com/test_session",
            client_secret = "cs_test_secret",
            client_reference_id = Order.Id,
            amount_total = Amount ?? (long)(Order.Total * 100),
            currency = "cad",
            livemode = Live,
            payment_status = Paid ? "paid" : "unpaid",
            status = expired ? "expired" : Paid ? "complete" : "open"
        });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

sealed class FakeEmail : HttpMessageHandler
{
    public string Body = "";
    public string Auth = "";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.ToString() != "https://api.resend.com/emails") throw new Exception("Wrong email endpoint");
        Body = await request.Content!.ReadAsStringAsync(ct);
        Auth = request.Headers.Authorization!.ToString();
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
    }
}

sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}
