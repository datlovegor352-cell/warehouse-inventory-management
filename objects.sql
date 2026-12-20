CREATE OR REPLACE VIEW v_product_cost AS SELECT p.id,p.name,COALESCE(m.material_cost,0) material_cost,COALESCE(o.operation_cost,0) operation_cost FROM products p LEFT JOIN (SELECT n.product_id,SUM(n.norm*m.price) material_cost FROM material_norms n JOIN materials m ON m.id=n.material_id GROUP BY n.product_id) m ON m.product_id=p.id LEFT JOIN (SELECT n.product_id,SUM(n.hours*o.rate_hour) operation_cost FROM operation_norms n JOIN operations o ON o.id=n.operation_id GROUP BY n.product_id) o ON o.product_id=p.id;
CREATE OR REPLACE VIEW v_order_cost AS SELECT o.id,c.name customer,o.status,ROUND(COALESCE(SUM(l.quantity*(p.material_cost+p.operation_cost)),0),2) total FROM orders o JOIN customers c ON c.id=o.customer_id LEFT JOIN order_lines l ON l.order_id=o.id LEFT JOIN v_product_cost p ON p.id=l.product_id GROUP BY o.id,c.name,o.status;
DROP PROCEDURE IF EXISTS sp_create_order;
DELIMITER $$
CREATE PROCEDURE sp_create_order(IN customer VARCHAR(32),IN actor INT,IN product INT,IN qty INT)
BEGIN
 DECLARE oid INT;
 DECLARE EXIT HANDLER FOR SQLEXCEPTION BEGIN ROLLBACK; RESIGNAL; END;
 IF qty<=0 THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Количество должно быть положительным'; END IF;
 START TRANSACTION;
 INSERT INTO orders(customer_id,created_by) VALUES(customer,actor);
 SET oid=LAST_INSERT_ID();
 INSERT INTO order_lines(order_id,product_id,quantity) VALUES(oid,product,qty);
 COMMIT;
 SELECT oid id;
END$$
DELIMITER ;
DROP PROCEDURE IF EXISTS sp_change_status;
DELIMITER $$
CREATE PROCEDURE sp_change_status(IN oid INT,IN new_status VARCHAR(30))
BEGIN
 IF new_status='В производстве' THEN
  INSERT IGNORE INTO production_orders(order_id,launch_date,department) VALUES(oid,CURRENT_DATE,'Основное подразделение');
 END IF;
 UPDATE orders SET status=new_status WHERE id=oid;
END$$
DELIMITER ;
DROP PROCEDURE IF EXISTS sp_unblock;
DELIMITER $$
CREATE PROCEDURE sp_unblock(IN uid INT)
BEGIN
 UPDATE users SET blocked=FALSE,failed_attempts=0 WHERE id=uid;
END$$
DELIMITER ;
DROP TRIGGER IF EXISTS tr_order_created;
CREATE TRIGGER tr_order_created AFTER INSERT ON orders FOR EACH ROW INSERT INTO order_audit(order_id,new_status) VALUES(NEW.id,NEW.status);
DROP TRIGGER IF EXISTS tr_order_status;
DELIMITER $$
CREATE TRIGGER tr_order_status AFTER UPDATE ON orders FOR EACH ROW
BEGIN
 IF OLD.status<>NEW.status THEN INSERT INTO order_audit(order_id,old_status,new_status) VALUES(NEW.id,OLD.status,NEW.status); END IF;
END$$
DELIMITER ;


CREATE VIEW v_load AS
 SELECT w.id,w.name,count(p.id) capacity,count(c.id) occupied,count(p.id)-count(c.id) free,
 coalesce(round(100*count(c.id)/nullif(count(p.id),0),1),0) pct,
 coalesce(round(sum(c.length_cm*c.width_cm*c.height_cm)/1000000,3),0) volume
 FROM warehouses w LEFT JOIN zones z ON z.warehouse_id=w.id LEFT JOIN storage_places p ON p.zone_id=z.id LEFT JOIN cargo_places c ON c.place_id=p.id GROUP BY w.id;
CREATE VIEW v_cargo AS
 SELECT c.*,r.tracking,r.destination,r.warehouse_id,r.created_by,r.created_at,u.name customer,w.name origin,p.code,t.name kind,b.name packing,h.status,o.id version
 FROM cargo_places c JOIN requests r ON r.id=c.request_id JOIN customers u ON u.id=r.customer_id JOIN warehouses w ON w.id=r.warehouse_id
 JOIN cargo_types t ON t.id=c.type_id JOIN packaging b ON b.id=c.package_id LEFT JOIN storage_places p ON p.id=c.place_id
 JOIN warehouse_operations o ON o.id=(SELECT max(id) FROM warehouse_operations WHERE cargo_id=c.id) JOIN status_history h ON h.operation_id=o.id;
DELIMITER $$
CREATE TRIGGER received AFTER INSERT ON cargo_places FOR EACH ROW
BEGIN
 INSERT INTO warehouse_operations(cargo_id,actor,action) SELECT NEW.id,created_by,'Приёмка' FROM requests WHERE id=NEW.request_id;
END$$
CREATE TRIGGER record_status AFTER INSERT ON warehouse_operations FOR EACH ROW
BEGIN
 INSERT INTO status_history VALUES(NEW.id,CASE NEW.action WHEN 'Приёмка' THEN 'Зона приёмки' WHEN 'На погрузку' THEN 'Зона погрузки' WHEN 'Отгрузка' THEN 'Отгружено' ELSE 'На хранении' END);
END$$
CREATE PROCEDURE add_place(IN req INT,IN num INT,IN typ INT,IN descr VARCHAR(200),IN pack INT,IN l DECIMAL(9,2),IN w DECIMAL(9,2),IN h DECIMAL(9,2),IN mass DECIMAL(9,2))
BEGIN
 DECLARE labor,materials DECIMAL(20,9);
 SELECT SUM(n.qty*i.rate) INTO labor FROM cargo_cost_norms n JOIN cost_items i ON i.id=n.item_id WHERE n.type_id=typ AND i.packaging_id IS NULL;
 SELECT SUM(n.qty*i.rate) INTO materials FROM cargo_cost_norms n JOIN cost_items i ON i.id=n.item_id WHERE n.type_id=typ AND i.packaging_id=pack;
 INSERT INTO cargo_places(request_id,seq,type_id,description,package_id,length_cm,width_cm,height_cm,kg,cost)
 VALUES(req,num,typ,descr,pack,l,w,h,mass,coalesce(labor,0)+coalesce(materials,0));
END$$
CREATE PROCEDURE move_cargo(IN cid INT,IN uid INT,IN dest INT,IN act VARCHAR(30),IN ver BIGINT)
BEGIN
 DECLARE prev,wh INT;
 DECLARE lastid BIGINT;
 DECLARE lastaction VARCHAR(30);
 SELECT c.place_id,r.warehouse_id INTO prev,wh FROM cargo_places c JOIN requests r ON r.id=c.request_id WHERE c.id=cid FOR UPDATE;
 SELECT id,action INTO lastid,lastaction FROM warehouse_operations WHERE cargo_id=cid ORDER BY id DESC LIMIT 1 FOR UPDATE;
 IF wh IS NULL OR ver<>lastid OR lastaction='Отгрузка' OR NOT EXISTS(SELECT 1 FROM warehouse_users WHERE id=uid AND role='keeper' AND warehouse_id=wh) THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Обновите список грузов'; END IF;
 IF act='Хранение' THEN
  IF dest=prev OR NOT EXISTS(SELECT 1 FROM storage_places p JOIN zones z ON z.id=p.zone_id WHERE p.id=dest AND z.warehouse_id=wh) THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Выберите другое место'; END IF;
  SET act=IF(prev IS NULL,'Размещение','Перемещение');
 ELSEIF act IN ('На погрузку','Отгрузка') AND lastaction<>act THEN SET dest=NULL;
 ELSE SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Проверьте операцию'; END IF;
 UPDATE cargo_places SET place_id=dest WHERE id=cid;
 INSERT INTO warehouse_operations(cargo_id,actor,action,source_id,target_id) VALUES(cid,uid,act,prev,dest);
END$$
CREATE PROCEDURE request_total(IN req INT)
BEGIN
 SELECT round(sum(cost),2) total FROM cargo_places WHERE request_id=req;
END$$
DELIMITER ;
