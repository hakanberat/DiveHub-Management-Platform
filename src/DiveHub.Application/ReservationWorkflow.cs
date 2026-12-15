using DiveHub.Domain;

namespace DiveHub.Application;

public static class ReservationWorkflow
{
    public static bool CanTransition(
        ReservationStatus current,
        ReservationStatus target) =>
        (current, target) is
            (ReservationStatus.Pending, ReservationStatus.Confirmed) or
            (ReservationStatus.Pending, ReservationStatus.Rejected) or
            (ReservationStatus.Confirmed, ReservationStatus.Cancelled);

    public static bool TryCancel(Reservation reservation, string reason)
    {
        if (!CanTransition(reservation.Status, ReservationStatus.Cancelled) ||
            string.IsNullOrWhiteSpace(reason) ||
            reason.Trim().Length > 1000)
        {
            return false;
        }

        reservation.Status = ReservationStatus.Cancelled;
        reservation.StatusReason = reason.Trim();
        reservation.BoatId = null;
        reservation.InstructorId = null;
        return true;
    }
}
