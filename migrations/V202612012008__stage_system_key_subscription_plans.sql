-- New terms have their own plan IDs. Existing subscriptions, renewal quotes,
-- and historical checkouts continue to reference the original plans.
-- Leave the new rows inactive until the system-key and quota paths are ready.
INSERT INTO public.subscription_plans (
    name, tier, description, monthly_price_usd, annual_price_usd,
    max_batch_size, max_products_per_month, max_concurrent_jobs,
    image_generation_quota, video_generation_quota, api_call_quota,
    storage_quota_gb, priority_support, custom_api_keys_allowed, is_active, sort_order
)
VALUES
    ('Starter', 'starter-system', 'Design, mockups, listings, standard videos and ZIP export with APCS keys.',
     7.04, NULL, 10, -1, 2, 40, 20, -1, 0.50, false, false, false, 1),
    ('Pro', 'pro-system', 'Higher limits, advanced listing tools and AI video with APCS keys.',
     16.02, NULL, 25, -1, 5, 100, 60, -1, 1.50, true, false, false, 2)
ON CONFLICT (tier) DO NOTHING;

INSERT INTO public.plan_features (plan_id, feature_code, is_enabled, limit_value)
SELECT plan.id, feature.code, true,
    CASE WHEN plan.tier = 'starter-system' THEN feature.starter_limit ELSE feature.pro_limit END
FROM public.subscription_plans plan
CROSS JOIN (VALUES
    ('design_images', NULL::integer, NULL::integer, false),
    ('design_variations', 2, 4, false),
    ('template_mockups', NULL, NULL, false),
    ('workflow_listing', NULL, NULL, false),
    ('standard_video', NULL, NULL, false),
    ('zip_export', NULL, NULL, false),
    ('system_image_keys', NULL, NULL, false),
    ('daily_design_image_cap', 10, 25, false),
    ('daily_mockup_cap', 20, 60, false),
    ('daily_listing_cap', 20, 60, false),
    ('monthly_listings', 120, 360, false),
    ('daily_video_cap', 4, 10, false),
    ('auto_approval', NULL, NULL, true),
    ('custom_mockup_templates', NULL, NULL, true),
    ('lifestyle_mockup', NULL, NULL, true),
    ('listing_regenerate', NULL, NULL, true),
    ('all_video_formats', NULL, NULL, true),
    ('ai_video', NULL, NULL, true),
    ('studio_keyframe', NULL, NULL, true)
) AS feature(code, starter_limit, pro_limit, pro_only)
WHERE plan.tier IN ('starter-system', 'pro-system')
  AND (NOT feature.pro_only OR plan.tier = 'pro-system')
ON CONFLICT (plan_id, feature_code) DO NOTHING;
