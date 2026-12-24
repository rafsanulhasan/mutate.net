#ifndef APPLICATION_COMPLIANCE_CALCULATOR_H
#define APPLICATION_COMPLIANCE_CALCULATOR_H

#include "application/product.h"

// The risk score and charges of the Compliance product.

#define COMPLIANCE_HIGH_AMOUNT WHOLE(15000)
#define COMPLIANCE_MEDIUM_AMOUNT WHOLE(3000)
#define COMPLIANCE_REVIEW_AT 30
#define COMPLIANCE_BLOCK_AT 60
#define COMPLIANCE_FEE_RATE 1000 // 0.10 %
#define COMPLIANCE_MINIMUM_FEE 0
#define COMPLIANCE_MAXIMUM_FEE WHOLE(10)
#define COMPLIANCE_INTERNATIONAL_SURCHARGE WHOLE(1)

// Weighs the signals, from 0 to 100.
int compliance_score(const RiskSignals *signals);

// Compares a score with the thresholds.
Decision compliance_decide(int score);

// Has a floor, a surcharge across borders and a cap.
Amount compliance_fee(Amount amount, bool international);

// Counts the decisions over a batch.
DecisionCounts compliance_summarize(const RiskSignals *batch, size_t count);

#endif
