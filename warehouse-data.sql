INSERT INTO warehouses VALUES(1,'Москва','Москва • Север','Учебный склад 1'),(2,'Казань','Казань • Центр','Учебный склад 2');
INSERT INTO zones VALUES(1,1,'А'),(2,1,'Б'),(3,2,'А'),(4,2,'Б');
INSERT INTO storage_places(zone_id,code) SELECT z.id,concat(w.city,'-',z.name,'-0',n) FROM zones z JOIN warehouses w ON w.id=z.warehouse_id CROSS JOIN (SELECT 1 n UNION SELECT 2 UNION SELECT 3 UNION SELECT 4 UNION SELECT 5) numbers;
INSERT INTO cargo_types(name) VALUES ('Обычный'),('Хрупкий'),('Крупногабаритный');
INSERT INTO packaging(name) VALUES ('Без упаковки'),('Коробка'),('Мешок'),('Деревянный каркас');
INSERT INTO cost_items(name,unit,rate,packaging_id) VALUES ('Приёмка','ч',540,NULL),('Обработка','ч',1040,NULL),('Коробка','шт.',80,2),('Мешок','шт.',30,3),('Брус','м',90,4),('Крепёж','шт.',2,4);
INSERT INTO cargo_cost_norms SELECT t.id,i.id,CASE i.id WHEN 1 THEN 0.1 WHEN 2 THEN 0.15*t.id WHEN 5 THEN 4*t.id WHEN 6 THEN 12 ELSE 1 END FROM cargo_types t CROSS JOIN cost_items i;
