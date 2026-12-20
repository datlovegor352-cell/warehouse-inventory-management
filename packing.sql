ALTER TABLE orders
 MODIFY created_by INT NULL,
 ADD COLUMN request_id INT NULL UNIQUE,
 ADD CONSTRAINT fk_order_request FOREIGN KEY (request_id) REFERENCES requests(id),
 ADD CONSTRAINT chk_order_source CHECK ((created_by IS NULL) <> (request_id IS NULL));
