#ifndef APPLICATION_FRAUD_CALCULATOR_H
#define APPLICATION_FRAUD_CALCULATOR_H

#include "application/product.h"

// The risk score and charges of the Fraud product.

#define FRAUD_HIGH_AMOUNT WHOLE(5000)
#define FRAUD_MEDIUM_AMOUNT WHOLE(1000)
#define FRAUD_REVIEW_AT 35
#define FRAUD_BLOCK_AT 65
#define FRAUD_FEE_RATE 0 // 0.00 %
#define FRAUD_MINIMUM_FEE 0
#define FRAUD_MAXIMUM_FEE 0
#define FRAUD_INTERNATIONAL_SURCHARGE 0

// Weighs the signals, from 0 to 100.
int fraud_score(const RiskSignals *signals);

// Compares a score with the thresholds.
Decision fraud_decide(int score);

// Has a floor, a surcharge across borders and a cap.
Amount fraud_fee(Amount amount, bool international);

// Counts the decisions over a batch.
DecisionCounts fraud_summarize(const RiskSignals *batch, size_t count);

#endif
