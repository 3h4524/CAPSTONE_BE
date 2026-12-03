-- Annual billing is 12 monthly payments with a 10% discount for the new APCS-key plans.
-- Store USD cents because subscription_plans.annual_price_usd is numeric(10,2).
UPDATE public.subscription_plans
SET annual_price_usd = ROUND(monthly_price_usd * 12 * 0.90, 2)
WHERE tier IN ('starter-system', 'pro-system');
