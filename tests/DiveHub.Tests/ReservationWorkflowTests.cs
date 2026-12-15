using DiveHub.Application;
using DiveHub.Domain;

namespace DiveHub.Tests;

public sealed class ReservationWorkflowTests
{
    [Theory]
    [InlineData(ReservationStatus.Pending, ReservationStatus.Confirmed, true)]
    [InlineData(ReservationStatus.Pending, ReservationStatus.Rejected, true)]
    [InlineData(ReservationStatus.Confirmed, ReservationStatus.Cancelled, true)]
    [InlineData(ReservationStatus.Rejected, ReservationStatus.Confirmed, false)]
    [InlineData(ReservationStatus.Cancelled, ReservationStatus.Confirmed, false)]
    [InlineData(ReservationStatus.Confirmed, ReservationStatus.Rejected, false)]
    public void Transition_matrix_is_enforced(
        ReservationStatus current,
        ReservationStatus target,
        bool expected)
    {
        Assert.Equal(expected, ReservationWorkflow.CanTransition(current, target));
    }

    [Fact]
    public void Cancelling_clears_resources_and_preserves_reason()
    {
        var reservation = new Reservation
        {
            Status = ReservationStatus.Confirmed,
            BoatId = 4,
            InstructorId = 7
        };

        var changed = ReservationWorkflow.TryCancel(reservation, "  Weather closure  ");

        Assert.True(changed);
        Assert.Equal(ReservationStatus.Cancelled, reservation.Status);
        Assert.Equal("Weather closure", reservation.StatusReason);
        Assert.Null(reservation.BoatId);
        Assert.Null(reservation.InstructorId);
    }

    [Fact]
    public void Cancellation_is_idempotently_rejected_after_first_transition()
    {
        var reservation = new Reservation { Status = ReservationStatus.Confirmed };

        Assert.True(ReservationWorkflow.TryCancel(reservation, "First reason"));
        Assert.False(ReservationWorkflow.TryCancel(reservation, "Second reason"));
        Assert.Equal("First reason", reservation.StatusReason);
    }
}
