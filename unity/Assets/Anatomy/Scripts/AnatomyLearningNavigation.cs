using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyViewer
    {
        AnatomyLearningMode? m_RequestedLearningMode;
        bool m_LearningNavigationRunning;
        TaskCompletionSource<bool> m_LearningNavigationCompletion;
        string m_LearningNavigationError;
        string m_LearningRequestedStatus;

        public AnatomyLearningMode? RequestedLearningMode => m_RequestedLearningMode;
        public bool TopicNavigationBusy => m_LearningNavigationRunning;
        public bool NavigationBusy => m_LearningNavigationRunning || RegionLoading || BiomechanicsTransitionBusy;
        public string NavigationError => m_LearningNavigationError;
        public string NavigationStatus => !string.IsNullOrEmpty(m_LearningNavigationError)
            ? m_LearningNavigationError : m_LearningRequestedStatus ??
                (RegionLoading ? "Loading anatomy..." : "");

        static string LearningTopicName(AnatomyLearningMode mode) =>
            mode == AnatomyLearningMode.Movement ? "MUSCULOSKELETAL MOTION" :
            mode == AnatomyLearningMode.FetalBrain ? "Fetal brain" : "Human anatomy";

        // Input remains usable while an import is busy. The most recent requested
        // topic wins; the single pump serializes topic changes with existing imports.
        public Task SelectLearningModeAsync(AnatomyLearningMode mode)
        {
            if ((int)mode < 0 || (int)mode > 2)
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (!IsLearningModeAvailable(mode))
            {
                if(!TopicNavigationBusy)ReportLearningNavigationError("Motion has been removed. Choose Human anatomy or Fetal brain.");
                return Task.CompletedTask;
            }
            m_RequestedLearningMode = mode;
            m_LearningRequestedStatus = "Opening " + LearningTopicName(mode) + "...";
            m_LearningNavigationError = null;
            m_PendingGuideSelection = null;
            var completion = m_LearningNavigationCompletion;
            if (!m_LearningNavigationRunning)
            {
                completion = new TaskCompletionSource<bool>();
                m_LearningNavigationCompletion = completion;
                m_LearningNavigationRunning = true;
                _ = RunLearningNavigationAsync(completion);
            }
            return completion.Task;
        }

        async Task RunLearningNavigationAsync(TaskCompletionSource<bool> completion)
        {
            try
            {
                while (this != null && m_RequestedLearningMode.HasValue)
                {
                    while (this != null && (RegionLoading || m_Root == null))
                        await Task.Yield();
                    if (this == null) break;
                    var requested = m_RequestedLearningMode.Value;
                    if (!IsLearningModeAvailable(requested))
                    {
                        m_RequestedLearningMode = null;
                        m_LearningRequestedStatus = null;
                        ReportLearningNavigationError("This topic is no longer available.");
                        continue;
                    }
                    m_LearningNavigationError = null;
                    // Keep the pending target available to subsequent arrow presses
                    // while this topic's asynchronous load is in flight.
                    try
                    {
                        // The dock is ready before the optional atlas manifest. Share
                        // its one startup request and retain early Fetal navigation.
                        if (requested == AnatomyLearningMode.FetalBrain)
                        {
                            await InitializeDevelopment(retryFailed: true);
                            if (this == null) break;
                            if (Development == null)
                                ReportLearningNavigationError("Fetal brain could not load: " + DevelopmentError);
                        }
                        // A new topic may arrive during manifest I/O. Avoid starting
                        // an obsolete expensive atlas import before the latest request.
                        if (m_RequestedLearningMode != requested) continue;
                        if (string.IsNullOrEmpty(m_LearningNavigationError))
                            await SelectLearningModeImmediateAsync(requested);
                    }
                    catch (Exception exception)
                    {
                        if (this != null)
                            ReportLearningNavigationError("Topic could not load: " + exception.Message);
                        Debug.LogException(exception);
                    }
                    if (this == null) break;
                    if (LearningMode != requested && string.IsNullOrEmpty(m_LearningNavigationError))
                        ReportLearningNavigationError(LearningTopicName(requested) + " could not load. Choose it again to retry.");
                    if (m_RequestedLearningMode == requested)
                    { m_RequestedLearningMode = null; m_LearningRequestedStatus = null; }
                }
            }
            catch (Exception exception)
            {
                if (this != null)
                    ReportLearningNavigationError("Topic could not load: " + exception.Message);
                Debug.LogException(exception);
            }
            finally
            {
                m_LearningNavigationRunning = false;
                completion.TrySetResult(true);
            }
        }

        void ReportLearningNavigationError(string message)
        {
            m_LearningNavigationError = message;
            CancelInvoke(nameof(HideStatus));
            if (m_Status != null)
            {
                m_Status.text = message;
                m_Status.gameObject.SetActive(true);
            }
        }
    }
}
