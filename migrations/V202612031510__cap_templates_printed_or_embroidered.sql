-- Caps are one product type, "cap": whether a cap is embroidered or printed is decided by the mock-up template it is
-- made with, since one Printify blueprint can offer both (a "front" embroidered and a "front_dtf" printed). The
-- separate "embroidered_cap" type allowed by V202612031353 is taken back out; no row uses it.

ALTER TABLE mockup_template_printify_links
    ADD COLUMN IF NOT EXISTS embroidered boolean NOT NULL DEFAULT false;

COMMENT ON COLUMN mockup_template_printify_links.embroidered IS
    'The design is embroidered on products made from this template (Printify''s embroidery print area), not printed.';

UPDATE products SET product_type = 'cap' WHERE product_type = 'embroidered_cap';
UPDATE mockup_templates SET product_type = 'cap' WHERE product_type = 'embroidered_cap';

ALTER TABLE products DROP CONSTRAINT IF EXISTS chk_products_type;
ALTER TABLE products ADD CONSTRAINT chk_products_type CHECK (
    product_type::text = ANY (ARRAY['tshirt', 'hoodie', 'mug', 'poster', 'tote_bag', 'phone_case', 'cap']::text[])
);

ALTER TABLE mockup_templates DROP CONSTRAINT IF EXISTS chk_mockup_templates_product_type;
ALTER TABLE mockup_templates ADD CONSTRAINT chk_mockup_templates_product_type CHECK (
    product_type::text = ANY (ARRAY['tshirt', 'hoodie', 'mug', 'poster', 'tote_bag', 'phone_case', 'cap']::text[])
);
