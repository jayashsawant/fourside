import test from 'node:test'
import assert from 'node:assert/strict'
import {limitError,bidKey} from './src/bid.ts'

test('an empty maximum keeps bidding manual', () => {
  assert.equal(limitError('', 150, 50, 3100),'')
})
test('automatic bidding respects reserve, increments and the current price', () => {
  for (const value of ['149', '151', '3150', '1.5', 'NaN']) assert.ok(limitError(value,150,50,3100))
  for (const value of ['150','300','3100']) assert.equal(limitError(value,150,50,3100),'')
})
test('a confirmation only applies to the reviewed offer', () => {
  const reviewed = bidKey('a',150,'450')
  assert.notEqual(reviewed,bidKey('a',200,'450'))
  assert.notEqual(reviewed,bidKey('a',150,'500'))
  assert.notEqual(reviewed,bidKey('b',150,'450'))
})
