using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.App;

public sealed partial class MainWindow
{
    private void RefreshTrialLink()
    {
        if (homeView is null) return;
        var link = homeView.FindControl<Button>("ResumeTrial")!;
        var active = ViewModel.FollowUp.Current;
        link.IsVisible = !ViewModel.IsImported && (active != null || ViewModel.FollowUp.Error);
        if (!link.IsVisible) return;
        var name = active == null ? T("TrackSaveError") : T("GuideResume") + "   ·   " + active.AppName;
        var state = active == null ? T("TrackTitle") : T("Track" + FollowUpEvaluator.Evaluate(active).Status);
        homeView.FindControl<TextBlock>("ResumeTrialName")!.Text = name;
        homeView.FindControl<TextBlock>("ResumeTrialState")!.Text = state;
        AutomationProperties.SetName(link, name + ". " + state);
    }

    private void RefreshInvestigationLink()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(RefreshInvestigationLink); return; }
        RefreshTrialLink();
        if (historyView is null) return;
        var workflow = ViewModel.FollowUp;
        var link = historyView.FindControl<Button>("ResumeFollowUp")!;
        link.IsVisible = workflow.Current is not null || workflow.Error;
        var title = workflow.Current is { } item
            ? T("TrackResume") + "   ·   " + item.AppName
            : T("TrackSaveError");
        historyView.FindControl<TextBlock>("ResumeLabel")!.Text = title;
        AutomationProperties.SetName(link, title);
    }

    private async void OpenFollowUp(Incident? incident)
    {
        var origin = ViewModel.Page;
        if (ViewModel.IsBusy || origin is not (AppPage.History or AppPage.Detail or AppPage.Home)) return;
        await ViewModel.FollowUp.Ready.ConfigureAwait(true);
        if (!IsVisible || ViewModel.Page != origin || ViewModel.IsBusy) return;
        if (origin == AppPage.Home && (ViewModel.IsImported ||
            (incident is not null && (homePresentation?.CanBeginTrial != true ||
             !ReferenceEquals(incident, homePresentation.TrialCandidate?.Incident))) ||
            (incident is null && ViewModel.FollowUp.Current is null && !ViewModel.FollowUp.Error))) return;
        if (origin == AppPage.Detail && (ViewModel.IsImported || incident is null ||
            !ReferenceEquals(incident, ViewModel.Selected?.Incident) || detailPresentation?.CanFollow != true)) return;
        var start = pageHost.Content switch
        {
            IncidentDetailView detail => SourceMark(detail.FollowButton),
            HomeView home => SourceMark(home.FindControl<Button>(incident is null ? "ResumeTrial" : "CheckChange")),
            HistoryView history => SourceMark(history.FindControl<Button>("ResumeFollowUp")),
            _ => null
        };
        followUpCandidate = incident;
        followUpReturn = origin;
        ViewModel.Navigate(AppPage.FollowUp);
        Dispatcher.UIThread.Post(() =>
        {
            if (pageHost.Content is not FollowUpView page) return;
            page.FindControl<Button>("CaseBack")?.Focus();
            PlayTrace(start, SourceMark(page), 225);
        }, DispatcherPriority.Loaded);
    }

    private FollowUpView CreateFollowUpView()
    {
        var view = new FollowUpView();
        view.Open(ViewModel, followUpCandidate);
        view.ReturnRequested += ReturnFromFollowUp;
        return view;
    }

    private void ReturnFromFollowUp()
    {
        var start = SourceMark(pageHost.Content as FollowUpView);
        ViewModel.Navigate(followUpReturn);
        Dispatcher.UIThread.Post(() =>
        {
            Button? target = pageHost.Content switch
            {
                IncidentDetailView detail => detail.FollowButton,
                HomeView home => home.FindControl<Button>(ViewModel.FollowUp.Current == null ? "CheckChange" : "ResumeTrial"),
                HistoryView history => history.FindControl<Button>("ResumeFollowUp"),
                _ => null
            };
            if (target is not { IsEffectivelyVisible: true }) return;
            target.Focus();
            PlayTrace(start, SourceMark(target), 205);
        }, DispatcherPriority.Loaded);
    }
}
