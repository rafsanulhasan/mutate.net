using Shop.Domain;

namespace Shop.Application;

public interface IOrderRepository
{
    Order? Find(int id);

    void Save(Order order);
}
