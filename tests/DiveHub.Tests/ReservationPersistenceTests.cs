using DiveHub.Api;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Tests;

public sealed class ReservationPersistenceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_admin_decisions_allow_only_first_writer()
    {
        await using var store = new TestDatabase();
        await store.InitializeAsync();
        var seed = await SeedAsync(store);

        await using (var db = store.CreateContext())
        {
            db.Reservations.Add(NewReservation(seed, ReservationStatus.Pending));
            await db.SaveChangesAsync(Ct);
        }

        await using var first = store.CreateContext();
        await using var second = store.CreateContext();
        var one = await first.Reservations.SingleAsync(Ct);
        var two = await second.Reservations.SingleAsync(Ct);

        one.Status = ReservationStatus.Confirmed;
        one.BoatId = seed.BoatId;
        one.InstructorId = seed.InstructorId;
        await first.SaveChangesAsync(Ct);

        two.Status = ReservationStatus.Rejected;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => second.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Cancelled_reservation_does_not_block_boat_or_instructor()
    {
        await using var store = new TestDatabase();
        await store.InitializeAsync();
        var seed = await SeedAsync(store);

        await using var db = store.CreateContext();
        db.Reservations.Add(NewReservation(seed, ReservationStatus.Cancelled));
        db.Reservations.Add(NewReservation(seed, ReservationStatus.Confirmed));
        await db.SaveChangesAsync(Ct);

        Assert.Equal(2, await db.Reservations.CountAsync(Ct));

        db.Reservations.Add(NewReservation(seed, ReservationStatus.Confirmed));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Notification_is_unique_per_recipient_event_but_allowed_for_each_admin()
    {
        await using var store = new TestDatabase();
        await store.InitializeAsync();
        var seed = await SeedAsync(store);
        long reservationId;

        await using (var db = store.CreateContext())
        {
            var reservation = NewReservation(seed, ReservationStatus.Pending);
            db.Reservations.Add(reservation);
            await db.SaveChangesAsync(Ct);
            reservationId = reservation.Id;

            db.CustomerNotifications.Add(NewNotification(seed.UserId, reservationId));
            await db.SaveChangesAsync(Ct);
            db.CustomerNotifications.Add(NewNotification(seed.UserId, reservationId));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        }

        await using (var db = store.CreateContext())
        {
            db.CustomerNotifications.Add(NewNotification(seed.SecondUserId, reservationId));
            await db.SaveChangesAsync(Ct);
            Assert.Equal(2, await db.CustomerNotifications.CountAsync(Ct));
        }
    }

    [Fact]
    public async Task Notification_queue_targets_only_selected_user_and_their_device()
    {
        await using var store = new TestDatabase();
        await store.InitializeAsync();
        var seed = await SeedAsync(store);

        await using var db = store.CreateContext();
        var reservation = NewReservation(seed, ReservationStatus.Pending);
        db.Reservations.Add(reservation);
        db.DeviceRegistrations.AddRange(
            NewDevice(seed.UserId, "a"),
            NewDevice(seed.SecondUserId, "b"));
        await db.SaveChangesAsync(Ct);

        var service = new UserNotificationService(db);
        await service.QueueAsync(
            [seed.UserId],
            reservation.Id,
            CustomerNotificationKind.ReservationConfirmed,
            "Confirmed",
            "Confirmed",
            Ct);
        await db.SaveChangesAsync(Ct);

        var notification = await db.CustomerNotifications.SingleAsync(Ct);
        var delivery = await db.PushDeliveries
            .Include(x => x.DeviceRegistration)
            .SingleAsync(Ct);
        Assert.Equal(seed.UserId, notification.CustomerUserId);
        Assert.Equal(seed.UserId, delivery.DeviceRegistration.UserId);
    }

    [Fact]
    public async Task Commerce_notification_deduplication_prevents_duplicate_delivery()
    {
        await using var store = new TestDatabase();
        await store.InitializeAsync();
        var seed = await SeedAsync(store);
        await using var db = store.CreateContext();
        db.DeviceRegistrations.Add(NewDevice(seed.UserId, "c"));
        await db.SaveChangesAsync(Ct);
        var service = new UserNotificationService(db);

        await service.QueueCommerceAsync(
            seed.UserId,
            CustomerNotificationKind.OrderCreated,
            "order:test:created",
            "Order received",
            "Order received",
            Ct);
        await service.QueueCommerceAsync(
            seed.UserId,
            CustomerNotificationKind.OrderCreated,
            "order:test:created",
            "Order received",
            "Order received",
            Ct);

        Assert.Equal(1, await db.CustomerNotifications.CountAsync(
            x => x.DeduplicationKey == "order:test:created", Ct));
        Assert.Equal(1, await db.PushDeliveries.CountAsync(Ct));
    }

    private static async Task<Seed> SeedAsync(TestDatabase store)
    {
        var userId = Guid.NewGuid();
        var secondUserId = Guid.NewGuid();
        await using var db = store.CreateContext();
        db.Users.AddRange(
            new ApplicationUser { Id = userId, UserName = "one@example.test", NormalizedUserName = "ONE@EXAMPLE.TEST", Email = "one@example.test" },
            new ApplicationUser { Id = secondUserId, UserName = "two@example.test", NormalizedUserName = "TWO@EXAMPLE.TEST", Email = "two@example.test" });
        var activity = new Activity { Name = "Test dive", MaxParticipants = 10, IsPublished = true };
        var boat = new Boat { Name = "Test boat", Capacity = 10 };
        var instructor = new StaffMember { FullName = "Test instructor" };
        db.AddRange(activity, boat, instructor);
        await db.SaveChangesAsync(Ct);
        return new(userId, secondUserId, activity.Id, boat.Id, instructor.Id);
    }

    private static Reservation NewReservation(Seed seed, ReservationStatus status) => new()
    {
        CustomerUserId = seed.UserId,
        ActivityId = seed.ActivityId,
        ActivityDate = new DateOnly(2030, 5, 20),
        ParticipantCount = 2,
        Status = status,
        BoatId = seed.BoatId,
        InstructorId = seed.InstructorId,
        Currency = "EUR"
    };

    private static CustomerNotification NewNotification(Guid userId, long reservationId) => new()
    {
        CustomerUserId = userId,
        ReservationId = reservationId,
        Kind = CustomerNotificationKind.ReservationRequested,
        Title = "New request",
        Message = "New request"
    };

    private static DeviceRegistration NewDevice(Guid userId, string suffix)
    {
        var token = new string(suffix[0], 40);
        return new DeviceRegistration
        {
            UserId = userId,
            InstallationId = new string(suffix[0], 32),
            Token = token,
            TokenHash = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(token)),
            Platform = "Android"
        };
    }

    private sealed record Seed(
        Guid UserId,
        Guid SecondUserId,
        int ActivityId,
        int BoatId,
        int InstructorId);
}
