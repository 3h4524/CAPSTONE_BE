-- Caps join the product types: "cap" (a printed cap, such as a foam trucker hat) and "embroidered_cap" (the design is
-- stitched in thread). Both make the "headwear" product line (ProductLines.Headwear). Only values are added, so the
-- release still running keeps working.

ALTER TABLE products DROP CONSTRAINT IF EXISTS chk_products_type;
ALTER TABLE products ADD CONSTRAINT chk_products_type CHECK (
    product_type::text = ANY (ARRAY['tshirt', 'hoodie', 'mug', 'poster', 'tote_bag', 'phone_case', 'cap', 'embroidered_cap']::text[])
);

ALTER TABLE mockup_templates DROP CONSTRAINT IF EXISTS chk_mockup_templates_product_type;
ALTER TABLE mockup_templates ADD CONSTRAINT chk_mockup_templates_product_type CHECK (
    product_type::text = ANY (ARRAY['tshirt', 'hoodie', 'mug', 'poster', 'tote_bag', 'phone_case', 'cap', 'embroidered_cap']::text[])
);
