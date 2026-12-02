CREATE TABLE IF NOT EXISTS Customers (
    Id INTEGER PRIMARY KEY, Name TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS Cars (
    Id INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL REFERENCES Customers(Id),
    Model TEXT NOT NULL, UNIQUE(Id, CustomerId)
);
CREATE TABLE IF NOT EXISTS Services (
    Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price REAL NOT NULL CHECK(Price >= 0)
);
CREATE TABLE IF NOT EXISTS Mechanics (
    Id INTEGER PRIMARY KEY, Name TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS RepairOrders (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CustomerId INTEGER NOT NULL REFERENCES Customers(Id),
    CarId INTEGER NOT NULL,
    ServiceId INTEGER NOT NULL REFERENCES Services(Id),
    Description TEXT NOT NULL CHECK(length(trim(Description)) > 0),
    MechanicId INTEGER REFERENCES Mechanics(Id),
    AssignedFrom INTEGER,
    AssignedUntil INTEGER,
    Status TEXT NOT NULL DEFAULT 'Created' CHECK(Status IN ('Created','Assigned','InProgress','Completed')),
    FOREIGN KEY(CarId, CustomerId) REFERENCES Cars(Id, CustomerId) DEFERRABLE INITIALLY DEFERRED,
    CHECK((MechanicId IS NULL AND AssignedFrom IS NULL AND AssignedUntil IS NULL)
       OR (MechanicId IS NOT NULL AND AssignedFrom IS NOT NULL AND AssignedUntil IS NOT NULL AND AssignedFrom < AssignedUntil)),
    CHECK(Status NOT IN ('Assigned','InProgress') OR MechanicId IS NOT NULL)
);
INSERT OR IGNORE INTO Customers VALUES(1,'Иван Петров'),(2,'Nikita Andreevich');
INSERT OR IGNORE INTO Cars VALUES(1,1,'Toyota Corolla'),(2,2,'Camry 3.6');
INSERT OR IGNORE INTO Services VALUES(1,'Диагностика',50);
INSERT OR IGNORE INTO Mechanics VALUES(1,'Алексей Орлов'),(2,'Иван Смирнов');
CREATE TABLE IF NOT EXISTS ReplicaState (
    Id INTEGER PRIMARY KEY CHECK(Id=1), Revision INTEGER NOT NULL CHECK(Revision>=0)
);
INSERT OR IGNORE INTO ReplicaState VALUES(1,0);
