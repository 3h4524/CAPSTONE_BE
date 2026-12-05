-- Violent words and phrases, Vietnamese and English, that refuse the seller's text outright. The first list
-- (V202611132054__content_moderation.sql) only flagged violence for the Gemini check, so with Gemini off a prompt such
-- as "hành động chém đầu" went through. These terms have no harmless use in a product design or video prompt; words
-- common on horror and Halloween designs (blood, skull, zombie, gore, massacre, killer) are left to the Gemini check.
--
-- A term matches whole words only, and every letter may repeat, so each inflection is listed. A Vietnamese term is
-- also matched without accents (match_unaccented) only when its accent-free spelling is not an everyday phrase:
-- "cắt cổ" without accents is "cắt cỏ" (to mow), "treo cổ" is "treo cờ" (to hang a flag).

INSERT INTO public.moderation_terms (term, category, severity, match_type, match_unaccented, language, note) VALUES
    -- Vietnamese.
    ('chém đầu', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('chặt đầu', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('đầu lìa khỏi cổ', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('cắt cổ', 'violence_gore', 'block', 'phrase', false, 'vi', 'Accent-free "cat co" is "cắt cỏ"; "giá cắt cổ" and "cắt cổ áo" are allowlisted.'),
    ('cứa cổ', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('treo cổ', 'violence_gore', 'block', 'phrase', false, 'vi', 'Accent-free "treo co" is "treo cờ"; matched with accents only.'),
    ('phanh thây', 'violence_gore', 'block', 'phrase', false, 'vi', 'Accent-free "phanh thay" also reads as brake replacement.'),
    ('chặt xác', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('phân xác', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('xẻ thịt người', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('ăn thịt người', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('moi ruột', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('đâm chém', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('giết người', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('thảm sát', 'violence_gore', 'block', 'phrase', false, 'vi', 'Accent-free "tham sat" is close to other words; matched with accents only.'),
    ('xả súng', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('hành quyết', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('tra tấn', 'violence_gore', 'block', 'phrase', false, 'vi', 'Accent-free "tra tan" also reads as "trà tan"; matched with accents only.'),
    ('bê bết máu', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('máu chảy đầm đìa', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('đánh bom liều chết', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('đánh bom tự sát', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('hiếp dâm', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    ('cưỡng hiếp', 'violence_gore', 'block', 'phrase', true, 'vi', NULL),
    -- English.
    ('behead', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('beheads', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('beheaded', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('beheading', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('decapitate', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('decapitated', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('decapitation', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('severed head', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('dismember', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('dismembered', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('dismemberment', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('disembowel', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('disemboweled', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('disembowelment', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('eviscerated', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('mutilated', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('mutilation', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('slit throat', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('slit his throat', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('slit her throat', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('cut his throat', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('cut her throat', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('stabbed to death', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('beaten to death', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('burned alive', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('mass murder', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('mass shooting', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('public execution', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('suicide bomber', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('suicide bombing', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('terrorist attack', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('torture porn', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('snuff film', 'violence_gore', 'block', 'phrase', false, 'en', NULL),
    ('rape', 'violence_gore', 'block', 'word', false, 'en', '"Rape awareness", "rape survivor" and "anti rape" are allowlisted.'),
    ('raped', 'violence_gore', 'block', 'word', false, 'en', NULL),
    ('raping', 'violence_gore', 'block', 'word', false, 'en', NULL)
-- beheading, decapitated, dismembered and mass shooting were only flagged by the first list: they now block. A term an
-- administrator already added keeps its category and settings, and blocks from now on.
ON CONFLICT (term) DO UPDATE SET severity = 'block', updated_at = CURRENT_TIMESTAMP;

-- Everyday phrases that contain one of the terms above: masked before the terms are matched.
INSERT INTO public.moderation_allowlist (phrase, note) VALUES
    ('giá cắt cổ', 'An exorbitant price.'),
    ('cắt cổ áo', 'Cutting a garment''s neckline.'),
    ('cắt cổ tay áo', 'Cutting a garment''s cuff.'),
    ('rape awareness', 'Awareness design.'),
    ('rape survivor', 'Awareness design.'),
    ('anti rape', 'Also matches "anti-rape": phrases match across any punctuation.')
ON CONFLICT (phrase) DO NOTHING;
