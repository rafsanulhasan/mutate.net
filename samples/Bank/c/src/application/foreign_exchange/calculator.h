#ifndef APPLICATION_FOREIGN_EXCHANGE_CALCULATOR_H
#define APPLICATION_FOREIGN_EXCHANGE_CALCULATOR_H

#include "application/product.h"

// The risk score and charges of the Foreign Exchange product.

#define FOREIGN_EXCHANGE_HIGH_AMOUNT WHOLE(20000)
#define FOREIGN_EXCHANGE_MEDIUM_AMOUNT WHOLE(5000)
#define FOREIGN_EXCHANGE_REVIEW_AT 45
#define FOREIGN_EXCHANGE_BLOCK_AT 80
#define FOREIGN_EXCHANGE_FEE_RATE 4000 // 0.40 %
#define FOREIGN_EXCHANGE_MINIMUM_FEE WHOLE(1)
#define FOREIGN_EXCHANGE_MAXIMUM_FEE WHOLE(75)
#define FOREIGN_EXCHANGE_INTERNATIONAL_SURCHARGE WHOLE(5)

// Weighs the signals, from 0 to 100.
int foreign_exchange_score(const RiskSignals *signals);

// Compares a score with the thresholds.
Decision foreign_exchange_decide(int score);

// Has a floor, a surcharge across borders and a cap.
Amount foreign_exchange_fee(Amount amount, bool international);

// Counts the decisions over a batch.
DecisionCounts foreign_exchange_summarize(const RiskSignals *batch, size_t count);

#endif
