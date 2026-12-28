using TotalWarModTool.Updates;

namespace TotalWarModTool.App.Tests;

public class UpdateOnCloseTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    // One program folder per name, so that each update has its own lock.
    private UpdatePaths Paths(string name) => new(_temp.File("updates"), _temp.File(name));

    private PreparedUpdate Prepared(string name) =>
        new(new AppVersion(1, 2, 3), _temp.File(name + " staging"), UpdateLock.TryAcquire(Paths(name))!);

    [Fact] public void A_withdrawn_wish_does_not_come_back_with_a_later_close()
    {
        var wish = new UpdateOnClose();
        wish.Want(Prepared("app"));

        wish.Withdraw();
        wish.WindowClosed();

        Assert.Null(wish.Take());
        Assert.False(UpdateLock.IsHeld(Paths("app")));
    }

    [Fact] public void Without_a_closed_window_nothing_is_taken()
    {
        var wish = new UpdateOnClose();
        var update = Prepared("app");
        wish.Want(update);

        Assert.Null(wish.Take());

        wish.WindowClosed();                                                     // the wish was kept
        using var taken = wish.Take();
        Assert.Same(update, taken);
    }

    [Fact] public void A_taken_update_still_holds_its_lock()
    {
        var wish = new UpdateOnClose();
        wish.Want(Prepared("app"));
        wish.WindowClosed();

        using var taken = wish.Take();
        wish.Withdraw();                                                         // the ownership is gone, nothing to release

        Assert.NotNull(taken);
        Assert.True(UpdateLock.IsHeld(Paths("app")));
        Assert.Null(wish.Take());
    }

    [Fact] public void A_second_wish_releases_the_first()
    {
        var wish = new UpdateOnClose();
        wish.Want(Prepared("first"));
        var second = Prepared("second");

        wish.Want(second);
        wish.Want(second);                                                       // the same one again is not a former one

        Assert.False(UpdateLock.IsHeld(Paths("first")));
        Assert.True(UpdateLock.IsHeld(Paths("second")));
        wish.Withdraw();
        Assert.False(UpdateLock.IsHeld(Paths("second")));
    }

    [Fact] public void A_new_wish_waits_for_its_own_closed_window()
    {
        var wish = new UpdateOnClose();
        wish.WindowClosed();

        wish.Want(Prepared("app"));

        Assert.Null(wish.Take());
        wish.Withdraw();
    }
}
