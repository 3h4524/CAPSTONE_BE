-- Supports MarketInsightsService filters while excluding snapshots that can never
-- participate in a matched-query market insight.
CREATE INDEX IF NOT EXISTS idx_market_listing_snapshot_platform_observed_matched
    ON public.market_listing_snapshots (platform, observed_at DESC)
    WHERE matched_query IS NOT NULL;
