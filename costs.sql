SELECT p.name AS `Изделие`,
       ROUND(p.material_cost, 3) AS `Материалы`, ROUND(p.operation_cost, 2) AS `Работы`,
       ROUND(p.material_cost + p.operation_cost, 3) AS `На единицу`,
       2 AS `Штук`,
       ROUND(2 * (p.material_cost + p.operation_cost), 2) AS `Итого, руб.`
FROM pp05_v09.v_product_cost AS p
WHERE p.id = 1;

SELECT p.name AS `Изделие`, q.qty AS `Штук`,
       ROUND(q.qty * (p.material_cost + p.operation_cost), 2) AS `Итого, руб.`,
       q.expected AS `Вручную, руб.`,
       IF(ROUND(q.qty * (p.material_cost + p.operation_cost), 2) = q.expected,
          'Совпадает', 'Расхождение') AS `Сверка`
FROM pp05_v09.v_product_cost AS p
CROSS JOIN (
    SELECT 2 AS qty, 15546.37 AS expected
    UNION ALL SELECT 3, 23319.55
    UNION ALL SELECT 5, 38865.92
) AS q
WHERE p.id = 1
ORDER BY q.qty;