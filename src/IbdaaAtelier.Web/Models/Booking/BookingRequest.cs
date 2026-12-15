namespace IbdaaAtelier.Web.Models.Booking;

// Form-bound request contract for POST /pos/book.
// Keep the existing flat field names, types, defaults and cart JSON.
// Business rules remain in FreshProductService and its stored procedure.
public sealed class BookingRequest
{
    // Request identity and mode
    public Guid RequestKey { get; set; }
    public bool Preview { get; set; }
    public string? ConfirmedQuote { get; set; }
    public bool ScheduleOnly { get; set; }
    public int? OptionsLine { get; set; }

    // Customer
    public long CustomerId { get; set; }
    public bool WalkIn { get; set; }
    public string? WalkInName { get; set; }
    public string? WalkInMobile { get; set; }

    // Order items (existing JSON form field)
    public string Payload { get; set; } = null!;
    public bool Alteration { get; set; }
    public bool Mixed { get; set; }

    // Delivery
    public byte Channel { get; set; } = 1;
    public byte Fulfillment { get; set; } = 1;
    public string? WebsiteRef { get; set; }
    public string? Area { get; set; }
    public string? Block { get; set; }
    public string? Street { get; set; }
    public string? House { get; set; }
    public string? Notes { get; set; }
    public bool SavedAddress { get; set; }

    // Checkout payment
    public byte PaymentMethod { get; set; }
    public Guid? PaymentKey { get; set; }
    public decimal? PaymentAmount { get; set; }
    public decimal? PaymentTendered { get; set; }
    public string? PaymentReference { get; set; }

    // Optional second payment
    public byte SecondMethod { get; set; }
    public Guid? SecondKey { get; set; }
    public decimal? SecondAmount { get; set; }
    public decimal? SecondTendered { get; set; }
    public string? SecondReference { get; set; }
}
