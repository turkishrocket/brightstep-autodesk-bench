namespace KeyPlan.Core.Tests;

/// <summary>QA r6: the old KeepCopyOnRemove rule, now only "the run row is Check": the copy holds something we didn't make, something
/// that differs from what we drew, our fill differs, or a dependent view. Remove never deletes either way.</summary>
static class T
{
    public static bool NotAsMade(IEnumerable<Item> items, int deps, Record rec, bool fillEdited = false)
    {
        var l = items.ToList();
        return fillEdited || deps > 0 || Rerun.UserItems(l, rec).Count > 0 || Rerun.EditedItems(l, rec).Count > 0;
    }
}
