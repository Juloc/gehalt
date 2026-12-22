-- Rows for the page budget test (PageBudgetTests): run once, before the pages are asked, with the id of the test person as $1.
-- Made-up data only (SEC-06). A salary history is bounded by a working life: forty changes over ten years is a long one, so the pages are asked with that.
insert into history_events (id, user_id, effective_date, sort_order, event_type, title, note, patch)
select gen_random_uuid(), $1, date '2016-01-01' + (g - 1) * 91, 1, 'salary', 'Change ' || g || ' & more', 'Note ' || g,
       case when g = 1 then '{"name":"Test","annualGross":40000,"stateCode":"HE"}'::jsonb else jsonb_build_object('annualGross', 40000 + g * 500) end
from generate_series(1, 40) g;
