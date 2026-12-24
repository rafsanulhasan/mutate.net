#ifndef APPLICATION_PAYMENTS_CALCULATOR_H
#define APPLICATION_PAYMENTS_CALCULATOR_H

#include "application/product.h"

// The risk score and charges of the Payments product.

#define PAYMENTS_HIGH_AMOUNT WHOLE(10000)
#define PAYMENTS_MEDIUM_AMOUNT WHOLE(2500)
#define PAYMENTS_REVIEW_AT 40
#define PAYMENTS_BLOCK_AT 70
#define PAYMENTS_FEE_RATE 1500 // 0.15 %
#define PAYMENTS_MINIMUM_FEE 50
#define PAYMENTS_MAXIMUM_FEE WHOLE(25)
#define PAYMENTS_INTERNATIONAL_SURCHARGE 250

// Weighs the signals, from 0 to 100.
int payments_score(const RiskSignals *signals);

// Compares a score with the thresholds.
Decision payments_decide(int score);

// Has a floor, a surcharge across borders and a cap.
Amount payments_fee(Amount amount, bool international);

// Counts the decisions over a batch.
DecisionCounts payments_summarize(const RiskSignals *batch, size_t count);

#endif
