using System.Linq.Expressions;
using FluentValidation;

namespace ConsoleBookingApp.Handlers;

/// <summary>
/// Input rules shared by the booking queries: the hotel and room type identifiers. A query's validator includes
/// them with <c>Include(new BookingRules&lt;TQuery&gt;(q =&gt; q.HotelId, q =&gt; q.RoomType))</c>.
/// </summary>
/// <typeparam name="T">The query whose identifiers are checked.</typeparam>
internal sealed class BookingRules<T> : AbstractValidator<T>
{
    /// <summary>Checks the two identifiers <paramref name="hotelId"/> and <paramref name="roomType"/> select.</summary>
    /// <param name="hotelId">Selects the query's hotel id.</param>
    /// <param name="roomType">Selects the query's room type.</param>
    public BookingRules(Expression<Func<T, string>> hotelId, Expression<Func<T, string>> roomType)
    {
        RuleFor(hotelId).Length(2, 10).WithMessage("hotelId must be between 2 and 10 characters long.");
        RuleFor(roomType).Length(2, 10).WithMessage("roomType must be between 2 and 10 characters long.");
    }
}
