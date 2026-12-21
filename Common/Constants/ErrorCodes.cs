namespace APCS.Common.Constants;

/// <summary>
/// Provides canonical error codes used by API and application results.
/// </summary>
public static class ErrorCodes
{
    public const string Validation = "validation.failed";
    public const string Unexpected = "system.unexpected";
    public const string ExternalServiceUnavailable = "system.external_service_unavailable";
    public const string TooManyRequests = "system.too_many_requests";
    public const string RequestQueueFull = "system.request_queue_full";
    public const string Unauthorized = "auth.unauthorized";
    public const string Forbidden = "auth.forbidden";
    public const string EmailAlreadyExists = "auth.email_already_exists";
    public const string UserInactive = "auth.user_inactive";
    public const string RefreshTokenMissing = "auth.refresh_token_missing";
    public const string RefreshTokenInvalid = "auth.refresh_token_invalid";
    public const string RefreshTokenExpired = "auth.refresh_token_expired";
    public const string RefreshTokenReused = "auth.refresh_token_reused";
    public const string EmailNotVerified = "auth.email_not_verified";
    public const string VerificationTokenInvalid = "auth.verification_token_invalid";
    public const string VerificationTokenExpired = "auth.verification_token_expired";
    public const string PasswordResetTokenInvalid = "auth.password_reset_token_invalid";
    public const string PasswordResetTokenExpired = "auth.password_reset_token_expired";
    public const string PasswordIncorrect = "auth.password_incorrect";
    public const string UserNotFound = "users.not_found";
    public const string InvalidCredentials = "auth.invalid_credentials";
    public const string LoginCaptchaRequired = "auth.login_captcha_required";
    public const string LoginCaptchaInvalid = "auth.login_captcha_invalid";
    public const string LoginCaptchaNotRequired = "auth.login_captcha_not_required";
    public const string GoogleTokenInvalid = "auth.google_token_invalid";
    public const string GoogleEmailNotVerified = "auth.google_email_not_verified";
    public const string AdminTwoFactorInvalid = "auth.admin_2fa_invalid";
    public const string AdminTwoFactorExpired = "auth.admin_2fa_expired";
    public const string SubscriptionPlanNotFound = "subscriptions.plan_not_found";
    public const string SubscriptionPlanNotOnSale = "subscriptions.plan_not_on_sale";
    public const string SubscriptionAnnualNotAvailable = "subscriptions.annual_not_available";
    public const string SubscriptionAlreadySubscribed = "subscriptions.already_subscribed";
    public const string SubscriptionInvoiceNotFound = "subscriptions.invoice_not_found";
    public const string PaymentGatewayUnavailable = "payments.gateway_unavailable";
    public const string SubscriptionNoActivePlan = "subscriptions.no_active_plan";
    public const string SubscriptionTrialAlreadyUsed = "subscriptions.trial_already_used";
    public const string SubscriptionTrialNotAvailableWithPlan = "subscriptions.trial_not_available_with_plan";
    public const string SubscriptionTrialPlanUnavailable = "subscriptions.trial_plan_unavailable";
    public const string SubscriptionNothingToRenew = "subscriptions.nothing_to_renew";
    public const string SubscriptionRenewalNotDue = "subscriptions.renewal_not_due";
    public const string SubscriptionRenewBeforeUpgrade = "subscriptions.renew_before_upgrade";
    public const string SubscriptionTargetNotHigherTier = "subscriptions.target_not_higher_tier";
    public const string SubscriptionTargetNotLowerTier = "subscriptions.target_not_lower_tier";
    public const string SubscriptionNoScheduledDowngrade = "subscriptions.no_scheduled_downgrade";
    public const string SubscriptionInvoicePdfGenerationFailed = "subscriptions.invoice_pdf_generation_failed";
    public const string SubscriptionPlanNameOrTierTaken = "subscriptions.plan_name_or_tier_taken";
    public const string SubscriptionPlanHasSubscriptionHistory = "subscriptions.plan_has_subscription_history";
    public const string PlanFeatureNotFound = "subscriptions.plan_feature_not_found";
    public const string PlanFeatureInvalidChange = "subscriptions.plan_feature_invalid_change";
    public const string PlanAiReviewNotConfigured = "plan_ai_review.not_configured";
    public const string PlanAiReviewInProgress = "plan_ai_review.in_progress";
    public const string PlanAiReviewCoolingDown = "plan_ai_review.cooling_down";
    public const string TestReportNotFound = "test_reports.not_found";
    public const string TestReportRunInProgress = "test_reports.run_in_progress";
    public const string TestReportRunFailed = "test_reports.run_failed";
    public const string ImageEvaluationNotFound = "image_quality.evaluation_not_found";
    public const string ImageEvaluationThumbnailUploadFailed = "image_quality.thumbnail_upload_failed";
}
