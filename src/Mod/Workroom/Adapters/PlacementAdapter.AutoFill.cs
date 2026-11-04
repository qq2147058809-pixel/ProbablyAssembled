using System;
using System.Linq;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal AutoFillPlanner.Plan PreviewAutoFill(string family, bool machine, long expected, PCExpansion.Logic.Workroom.AutoFillSolver.Options options) =>
        AutoFillPlanner.Preview(family, machine, expected, options);
    internal bool ApplyAutoFill(PlacementRuntime runtime, AutoFillPlanner.Plan plan, bool partial)
    {
        if (!plan.CanFill || !plan.Complete && !partial || plan.Prepared == null || !SessionCurrent ||
            State.Epoch != plan.Epoch || State.Revision != plan.Revision ||
            plan.Added.Any(placement => !ReferenceEquals(State.Find(placement.Record.Id), placement.Record))) return false;
        if (!runtime.Publish(plan.Prepared)) return false;
        try { driver.Storage.NotifyText(AutoFillPlanner.Text("applied", plan.Added.Count)); }
        catch (Exception error) { runtime.Report("feedback", error); }
        return true;
    }
}
