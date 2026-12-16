namespace ConsoleBookingApp;

/// <summary>
/// The booking console's startup arguments, read with <c>app.Arguments&lt;BookingArgs&gt;()</c>:
/// <c>--hotels hotels.json --bookings bookings.json</c>. A missing or unknown one stops the app with exit code 64 and
/// the usage line built from this record.
/// </summary>
/// <param name="Hotels">The hotels file, read when the app starts.</param>
/// <param name="Bookings">The bookings file, read when the app starts and saved when bookings change.</param>
public record BookingArgs(string Hotels, string Bookings);
