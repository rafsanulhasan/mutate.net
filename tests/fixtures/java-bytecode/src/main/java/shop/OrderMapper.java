package shop;

import org.mapstruct.Mapper;

/** MapStruct writes the class that implements it. */
@Mapper
public interface OrderMapper {
    OrderView view(Order order);
}
